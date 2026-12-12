#define COBJMACROS
#define DIRECTDRAW_VERSION 0x0700
#define DIRECT3D_VERSION 0x0700
#include <windows.h>
#include <ddraw.h>
#include <d3d.h>
#include <stddef.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

enum { Width = 960, Height = 540, Passes = 128 };
enum Workload { Fill, Blend, Texture, EarlyZ };
static enum Workload workload;
static BOOL depth_ready;
static const char *const names[] = { "Color fill", "Alpha blend", "Bilinear filtering", "Early-Z" };

typedef struct {
    float x, y, z, rhw;
    DWORD color;
    float u, v;
} Vertex;

static LRESULT CALLBACK window_proc(HWND window, UINT message, WPARAM key, LPARAM param)
{
    if (message == WM_CLOSE || (message == WM_KEYDOWN && key == VK_ESCAPE)) {
        DestroyWindow(window);
        return 0;
    }
    if (message == WM_DESTROY) {
        PostQuitMessage(0);
        return 0;
    }
    if (message == WM_KEYDOWN && key >= '1' && (key <= '3' || (key == '4' && depth_ready)))
        workload = (enum Workload)(key - '1');
    return DefWindowProcA(window, message, key, param);
}

#define CHECK(call) do { \
    HRESULT result = (call); \
    if (FAILED(result)) { \
        fprintf(stderr, "[DX7] %s failed (0x%08lx)\n", #call, (unsigned long)result); \
        goto cleanup; \
    } \
} while (0)

int main(int argc, char **argv)
{
    unsigned long duration = 0;
    BOOL selected_workload = FALSE;
    for (int i = 1; i + 1 < argc; ++i) {
        if (strcmp(argv[i], "--duration") == 0) {
            duration = strtoul(argv[++i], NULL, 10);
        } else if (strcmp(argv[i], "--workload") == 0) {
            const char *id = argv[++i];
            selected_workload = TRUE;
            if (strcmp(id, "rop_rgba8") == 0) workload = Fill;
            else if (strcmp(id, "rop_blend") == 0) workload = Blend;
            else if (strcmp(id, "tmu_bdt") == 0) workload = Texture;
            else if (strcmp(id, "ds_earlyz") == 0) workload = EarlyZ;
            else {
                fprintf(stderr, "[DX7] Unknown workload: %s\n", id);
                return 1;
            }
        }
    }

    int status = 1;
    IDirectDraw7 *dd = NULL;
    IDirect3D7 *d3d = NULL;
    IDirect3DDevice7 *device = NULL;
    IDirectDrawSurface7 *primary = NULL, *target = NULL, *texture = NULL, *depth = NULL;
    IDirectDrawClipper *clipper = NULL;
    HINSTANCE instance = GetModuleHandleA(NULL);
    WNDCLASSA window_class = { 0 };
    window_class.lpfnWndProc = window_proc;
    window_class.hInstance = instance;
    window_class.lpszClassName = "GpuTDx7Stress";
    window_class.hCursor = LoadCursorA(NULL, IDC_ARROW);
    if (!RegisterClassA(&window_class))
        return 1;

    const DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
    RECT bounds = { 0, 0, Width, Height };
    AdjustWindowRect(&bounds, style, FALSE);
    HWND window = CreateWindowA(window_class.lpszClassName, "GPU-T Direct3D 7",
        style, CW_USEDEFAULT, CW_USEDEFAULT, bounds.right - bounds.left,
        bounds.bottom - bounds.top, NULL, NULL, instance, NULL);
    if (!window)
        return 1;
    ShowWindow(window, SW_SHOW);

    CHECK(DirectDrawCreateEx(NULL, (void **)&dd, &IID_IDirectDraw7, NULL));
    CHECK(IDirectDraw7_SetCooperativeLevel(dd, window, DDSCL_NORMAL));
    CHECK(IDirectDraw7_QueryInterface(dd, &IID_IDirect3D7, (void **)&d3d));

    DDSURFACEDESC2 desc = { 0 };
    desc.dwSize = sizeof(desc);
    desc.dwFlags = DDSD_CAPS;
    desc.ddsCaps.dwCaps = DDSCAPS_PRIMARYSURFACE;
    CHECK(IDirectDraw7_CreateSurface(dd, &desc, &primary, NULL));
    CHECK(IDirectDraw7_CreateClipper(dd, 0, &clipper, NULL));
    CHECK(IDirectDrawClipper_SetHWnd(clipper, 0, window));
    CHECK(IDirectDrawSurface7_SetClipper(primary, clipper));

    desc.dwFlags = DDSD_CAPS | DDSD_WIDTH | DDSD_HEIGHT;
    desc.dwWidth = Width;
    desc.dwHeight = Height;
    desc.ddsCaps.dwCaps = DDSCAPS_OFFSCREENPLAIN | DDSCAPS_3DDEVICE | DDSCAPS_VIDEOMEMORY;
    CHECK(IDirectDraw7_CreateSurface(dd, &desc, &target, NULL));
    DDSURFACEDESC2 zdesc = { 0 };
    zdesc.dwSize = sizeof(zdesc);
    zdesc.dwFlags = DDSD_CAPS | DDSD_WIDTH | DDSD_HEIGHT | DDSD_PIXELFORMAT;
    zdesc.dwWidth = Width;
    zdesc.dwHeight = Height;
    zdesc.ddsCaps.dwCaps = DDSCAPS_ZBUFFER | DDSCAPS_VIDEOMEMORY;
    zdesc.ddpfPixelFormat.dwSize = sizeof(zdesc.ddpfPixelFormat);
    zdesc.ddpfPixelFormat.dwFlags = DDPF_ZBUFFER;
    zdesc.ddpfPixelFormat.dwZBufferBitDepth = 16;
    zdesc.ddpfPixelFormat.dwZBitMask = 0xffff;
    depth_ready = SUCCEEDED(IDirectDraw7_CreateSurface(dd, &zdesc, &depth, NULL)) &&
        SUCCEEDED(IDirectDrawSurface7_AddAttachedSurface(target, depth));
    if (selected_workload && workload == EarlyZ && !depth_ready) {
        fprintf(stderr, "[DX7] Could not create a depth buffer.\n");
        goto cleanup;
    }
    HRESULT device_result = IDirect3D7_CreateDevice(d3d, &IID_IDirect3DHALDevice, target, &device);
    if (FAILED(device_result)) {
        fprintf(stderr, "[DX7] Direct3D7 HAL device unavailable (0x%08lx).\n", (unsigned long)device_result);
        goto cleanup;
    }

    desc.dwWidth = desc.dwHeight = 256;
    desc.dwFlags |= DDSD_PIXELFORMAT;
    desc.ddsCaps.dwCaps = DDSCAPS_TEXTURE | DDSCAPS_VIDEOMEMORY;
    desc.ddpfPixelFormat.dwSize = sizeof(desc.ddpfPixelFormat);
    desc.ddpfPixelFormat.dwFlags = DDPF_RGB;
    desc.ddpfPixelFormat.dwRGBBitCount = 32;
    desc.ddpfPixelFormat.dwRBitMask = 0x00ff0000;
    desc.ddpfPixelFormat.dwGBitMask = 0x0000ff00;
    desc.ddpfPixelFormat.dwBBitMask = 0x000000ff;
    CHECK(IDirectDraw7_CreateSurface(dd, &desc, &texture, NULL));

    DDSURFACEDESC2 locked = { 0 };
    locked.dwSize = sizeof(locked);
    CHECK(IDirectDrawSurface7_Lock(texture, NULL, &locked, DDLOCK_WAIT | DDLOCK_WRITEONLY, NULL));
    for (unsigned y = 0; y < 256; ++y) {
        DWORD *row = (DWORD *)((char *)locked.lpSurface + (ptrdiff_t)y * locked.lPitch);
        for (unsigned x = 0; x < 256; ++x)
            row[x] = ((x ^ y) & 16) ? 0x002bb6cc : 0x000c2340;
    }
    CHECK(IDirectDrawSurface7_Unlock(texture, NULL));

    D3DVIEWPORT7 viewport = { 0, 0, Width, Height, 0.0f, 1.0f };
    CHECK(IDirect3DDevice7_SetViewport(device, &viewport));
    CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_ZENABLE, FALSE));
    CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_ZFUNC, D3DCMP_LESS));
    CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_ZWRITEENABLE, TRUE));
    CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_CULLMODE, D3DCULL_NONE));
    CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_SRCBLEND, D3DBLEND_SRCALPHA));
    CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_DESTBLEND, D3DBLEND_INVSRCALPHA));
    CHECK(IDirect3DDevice7_SetTextureStageState(device, 0, D3DTSS_COLORARG1, D3DTA_DIFFUSE));
    CHECK(IDirect3DDevice7_SetTextureStageState(device, 0, D3DTSS_COLORARG2, D3DTA_TEXTURE));
    CHECK(IDirect3DDevice7_SetTextureStageState(device, 0, D3DTSS_MINFILTER, D3DTFN_LINEAR));
    CHECK(IDirect3DDevice7_SetTextureStageState(device, 0, D3DTSS_MAGFILTER, D3DTFG_LINEAR));

    Vertex quad[] = {
        { -.5f, -.5f, .5f, 1.f, 0x8029a8b8, 0.f, 0.f },
        { Width - .5f, -.5f, .5f, 1.f, 0x805548ad, 4.f, 0.f },
        { -.5f, Height - .5f, .5f, 1.f, 0x804f56be, 0.f, 4.f },
        { Width - .5f, Height - .5f, .5f, 1.f, 0x80164269, 4.f, 4.f }
    };

    ULONGLONG start = GetTickCount64(), sample = start;
    unsigned frames = 0;
    printf("[DX7] Selected %s\n", names[workload]);
    fflush(stdout);
    enum Workload active = (enum Workload)-1;
    puts("[DX7] 1: Color fill | 2: Alpha blend | 3: Bilinear filtering | Esc: Quit");
    if (depth_ready) puts("[DX7] 4: Early-Z");
    for (;;) {
        MSG message;
        while (PeekMessageA(&message, NULL, 0, 0, PM_REMOVE)) {
            if (message.message == WM_QUIT) {
                status = 0;
                goto cleanup;
            }
            TranslateMessage(&message);
            DispatchMessageA(&message);
        }

        ULONGLONG now = GetTickCount64();
        if (duration && (now - start) / 1000 >= duration) {
            status = 0;
            break;
        }
        if (IsIconic(window)) {
            frames = 0;
            sample = now;
            Sleep(50);
            continue;
        }
        if (active != workload) {
            active = workload;
            CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_ALPHABLENDENABLE, active == Blend));
            CHECK(IDirect3DDevice7_SetRenderState(device, D3DRENDERSTATE_ZENABLE, active == EarlyZ));
            CHECK(IDirect3DDevice7_SetTexture(device, 0, active == Texture ? texture : NULL));
            CHECK(IDirect3DDevice7_SetTextureStageState(device, 0, D3DTSS_COLOROP,
                active == Texture ? D3DTOP_MODULATE : D3DTOP_SELECTARG1));
            frames = 0;
            sample = now;
        }
        CHECK(IDirect3DDevice7_Clear(device, 0, NULL, D3DCLEAR_TARGET |
            (active == EarlyZ ? D3DCLEAR_ZBUFFER : 0), 0, 1.f, 0));
        CHECK(IDirect3DDevice7_BeginScene(device));
        for (unsigned pass = 0; pass < Passes; ++pass) {
            quad[0].color ^= 0x00101010;
            CHECK(IDirect3DDevice7_DrawPrimitive(device, D3DPT_TRIANGLESTRIP,
                D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1, quad, 4, 0));
        }
        CHECK(IDirect3DDevice7_EndScene(device));

        POINT origin = { 0, 0 };
        ClientToScreen(window, &origin);
        RECT dest = { origin.x, origin.y, origin.x + Width, origin.y + Height };
        CHECK(IDirectDrawSurface7_Blt(primary, &dest, target, NULL, DDBLT_WAIT, NULL));
        ++frames;
        if (now - sample >= 1000) {
            char title[160];
            double fps = frames * 1000.0 / (now - sample);
            snprintf(title, sizeof(title), "GPU-T DX7 | %s | %.1f FPS | 1 Fill / 2 Blend / 3 Texture%s",
                names[active], fps, depth_ready ? " / 4 Early-Z" : "");
            SetWindowTextA(window, title);
            printf("[DX7] %s: %.1f FPS, %.2f Gpixels/s submitted\n",
                names[active], fps, fps * Passes * Width * Height / 1e9);
            frames = 0;
            sample = now;
        }
    }

cleanup:
    if (device) IDirect3DDevice7_Release(device);
    if (texture) IDirectDrawSurface7_Release(texture);
    if (target) IDirectDrawSurface7_Release(target);
    if (depth) IDirectDrawSurface7_Release(depth);
    if (primary) IDirectDrawSurface7_Release(primary);
    if (clipper) IDirectDrawClipper_Release(clipper);
    if (d3d) IDirect3D7_Release(d3d);
    if (dd) IDirectDraw7_Release(dd);
    if (IsWindow(window)) DestroyWindow(window);
    return status;
}
