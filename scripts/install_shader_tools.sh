#!/usr/bin/env bash
set -e

# Target directory: tools/ (and .tools/)
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TOOLS_DIR="${REPO_ROOT}/tools"
DOT_TOOLS_DIR="${REPO_ROOT}/.tools"

mkdir -p "${TOOLS_DIR}" "${DOT_TOOLS_DIR}"

echo "[Tools] Checking shader compilation tools in ${TOOLS_DIR}..."

# 1. Slang (shader-slang)
if [ ! -x "${TOOLS_DIR}/shader-slang/bin/slangc" ] && [ ! -x "${DOT_TOOLS_DIR}/shader-slang/bin/slangc" ]; then
    if command -v slangc >/dev/null 2>&1; then
        echo "[Tools] Found system slangc, installing into tools/shader-slang..."
        mkdir -p "${TOOLS_DIR}/shader-slang/bin"
        cp -a "$(command -v slangc)" "${TOOLS_DIR}/shader-slang/bin/"
    else
        echo "[Tools] Downloading Slang compiler..."
        mkdir -p "${TOOLS_DIR}/shader-slang"
        SLANG_URL="https://github.com/shader-slang/slang/releases/download/v2026.1.1/slang-2026.1.1-linux-x86_64.zip"
        TEMP_ZIP="/tmp/slang.zip"
        if curl -sSL -f -o "${TEMP_ZIP}" "${SLANG_URL}" || wget -q -O "${TEMP_ZIP}" "${SLANG_URL}"; then
            unzip -q -o "${TEMP_ZIP}" -d "${TOOLS_DIR}/shader-slang"
            rm -f "${TEMP_ZIP}"
        else
            echo "[Tools] Warning: Could not download Slang compiler release."
        fi
    fi
fi

# 2. GLSL (glslangValidator / glslang)
if [ ! -x "${TOOLS_DIR}/glslang/bin/glslangValidator" ] && [ ! -x "${DOT_TOOLS_DIR}/glslang/bin/glslangValidator" ]; then
    if command -v glslangValidator >/dev/null 2>&1; then
        echo "[Tools] Found system glslangValidator, installing into tools/glslang..."
        mkdir -p "${TOOLS_DIR}/glslang/bin"
        cp -a "$(command -v glslangValidator)" "${TOOLS_DIR}/glslang/bin/"
        if command -v glslang >/dev/null 2>&1; then
            cp -a "$(command -v glslang)" "${TOOLS_DIR}/glslang/bin/"
        fi
    else
        echo "[Tools] Downloading glslang release..."
        mkdir -p "${TOOLS_DIR}/glslang/bin"
        GLSLANG_URL="https://github.com/KhronosGroup/glslang/releases/download/main-tot/glslang-master-linux-Release.zip"
        TEMP_ZIP="/tmp/glslang.zip"
        if curl -sSL -f -o "${TEMP_ZIP}" "${GLSLANG_URL}" || wget -q -O "${TEMP_ZIP}" "${GLSLANG_URL}"; then
            unzip -q -o "${TEMP_ZIP}" -d "${TOOLS_DIR}/glslang"
            rm -f "${TEMP_ZIP}"
        fi
    fi
fi

# 3. spvasm (spirv-as / spirv-tools)
if [ ! -x "${TOOLS_DIR}/spirv-tools/bin/spirv-as" ] && [ ! -x "${DOT_TOOLS_DIR}/spirv-tools/bin/spirv-as" ]; then
    if command -v spirv-as >/dev/null 2>&1; then
        echo "[Tools] Found system spirv-as, installing into tools/spirv-tools..."
        mkdir -p "${TOOLS_DIR}/spirv-tools/bin"
        cp -a "$(dirname "$(command -v spirv-as)")"/spirv-* "${TOOLS_DIR}/spirv-tools/bin/" 2>/dev/null || cp -a "$(command -v spirv-as)" "${TOOLS_DIR}/spirv-tools/bin/"
    else
        echo "[Tools] Downloading spirv-tools release..."
        mkdir -p "${TOOLS_DIR}/spirv-tools"
        SPIRV_URL="https://github.com/KhronosGroup/SPIRV-Tools/releases/download/v2026.1/spirv-tools-linux-x86_64.zip"
        TEMP_ZIP="/tmp/spirv-tools.zip"
        if curl -sSL -f -o "${TEMP_ZIP}" "${SPIRV_URL}" || wget -q -O "${TEMP_ZIP}" "${SPIRV_URL}"; then
            unzip -q -o "${TEMP_ZIP}" -d "${TOOLS_DIR}/spirv-tools"
            rm -f "${TEMP_ZIP}"
        fi
    fi
fi

# 4. HLSL (dxc / directx-shader-compiler)
if [ ! -x "${TOOLS_DIR}/dxc/bin/dxc" ] && [ ! -x "${DOT_TOOLS_DIR}/dxc/bin/dxc" ]; then
    if command -v dxc >/dev/null 2>&1; then
        echo "[Tools] Found system dxc, installing into tools/dxc..."
        mkdir -p "${TOOLS_DIR}/dxc/bin" "${TOOLS_DIR}/dxc/lib"
        cp -a "$(command -v dxc)"* "${TOOLS_DIR}/dxc/bin/" 2>/dev/null || cp -a "$(command -v dxc)" "${TOOLS_DIR}/dxc/bin/"
        cp -a /usr/lib/libdxcompiler* /usr/lib/libdxil* "${TOOLS_DIR}/dxc/lib/" 2>/dev/null || true
    else
        echo "[Tools] Downloading DirectX Shader Compiler (dxc)..."
        mkdir -p "${TOOLS_DIR}/dxc"
        DXC_URL="https://github.com/microsoft/DirectXShaderCompiler/releases/download/v1.8.2407/linux_dxc_2024_07_31.x86_64.tar.gz"
        TEMP_TAR="/tmp/dxc.tar.gz"
        if curl -sSL -f -o "${TEMP_TAR}" "${DXC_URL}" || wget -q -O "${TEMP_TAR}" "${DXC_URL}"; then
            tar -xzf "${TEMP_TAR}" -C "${TOOLS_DIR}/dxc"
            rm -f "${TEMP_TAR}"
        fi
    fi
fi

# Mirror to .tools for backward compatibility
cp -an "${TOOLS_DIR}"/* "${DOT_TOOLS_DIR}/" 2>/dev/null || true
cp -an "${DOT_TOOLS_DIR}"/* "${TOOLS_DIR}/" 2>/dev/null || true

echo "[Tools] Shader tools verification:"
echo "  Slang:    $(which "${TOOLS_DIR}/shader-slang/bin/slangc" 2>/dev/null || which "${DOT_TOOLS_DIR}/shader-slang/bin/slangc" 2>/dev/null || echo 'not found')"
echo "  GLSL:     $(which "${TOOLS_DIR}/glslang/bin/glslangValidator" 2>/dev/null || which "${DOT_TOOLS_DIR}/glslang/bin/glslangValidator" 2>/dev/null || echo 'not found')"
echo "  spvasm:   $(which "${TOOLS_DIR}/spirv-tools/bin/spirv-as" 2>/dev/null || which "${DOT_TOOLS_DIR}/spirv-tools/bin/spirv-as" 2>/dev/null || echo 'not found')"
echo "  HLSL/DXC: $(which "${TOOLS_DIR}/dxc/bin/dxc" 2>/dev/null || which "${DOT_TOOLS_DIR}/dxc/bin/dxc" 2>/dev/null || echo 'not found')"
