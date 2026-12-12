The embedded sample is one synthetic progressive H.264 IDR picture at 1920 × 1088.
It uses Baseline, 8-bit 4:2:0 and one slice. There are no external references.
The program supplies the SPS/PPS-derived picture parameters through DXVA.
The sample is stored as a three-byte Annex B start code followed by the IDR NAL.

```bash
ffmpeg -f lavfi -i testsrc2=size=1920x1088:rate=60 -frames:v 1 -c:v libx264 \
  -profile:v baseline -x264-params keyint=1:ref=1:slices=1:qp=26:aq-mode=0 -f h264 sample.h264
python3 - <<'PY'
import re
from pathlib import Path
nals = re.split(rb"\x00\x00\x00?\x01", Path("sample.h264").read_bytes())
idr, = (nal for nal in nals if nal and (nal[0] & 31) == 5)
Path("h264-idr.bin").write_bytes(b"\x00\x00\x01" + idr)
PY
```
