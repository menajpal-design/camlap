# Windows single passport photo export
Choose **একক ছবি** in Passport Studio, pick PNG or JPEG, enter 72–600 DPI and optionally enable an integer **maximum KiB**. **মাপ ও ফাইল যাচাই** shows the prepared encoded image, pixel dimensions, density, exact bytes/KiB and JPEG quality if applicable. The KiB ceiling means **at most KiB × 1024 bytes**, not a guaranteed exact file length. Save writes precisely those displayed bytes using a new filename; the original import and existing files are not overwritten.

The single-photo exporter derives pixel dimensions from current physical millimetres and selected density, renders against the captured original JPG/PNG bytes instead of enlarging the fixed 300-DPI studio preview, and follows the current orientation, crop controls and zoom. It reports if the selected output still requires upsampling the original crop. Studio/A4 print settings and Last Size do not change. Where active, the reviewed backdrop mask is conservatively projected to the original raster, retaining uncertain edges and details; the prepared preview may retain a fringe the smaller studio view did not show. Review before saving. JPEG composites any transparency on white. PNG uses lossless encoding. The embedded PNG pHYs density has unavoidable integer pixels-per-metre rounding; JPEG JFIF density is the exact integer DPI.

Limits: bounded original JPG/PNG input (32 MiB/24 MP), output 6 MP/32 MiB, one in-flight preparation, and at most nine JPEG quality attempts. PNG is never reduced to meet a cap. JPEG only varies quality, never pixel dimensions. If the limit cannot be met within the supported encoders/qualities, no file is written. The file size is measured after density metadata is written.

Portable independent density test (Pillow for PNG/JPEG readback only):

    python desktop/tests/passport-export/verify.py make /tmp/passport-export-fixtures
    dotnet run --project desktop/tests/passport-export/PassportExportSmoke.csproj -- /tmp/passport-export-fixtures
    python desktop/tests/passport-export/verify.py metadata /tmp/passport-export-fixtures

The hosted Windows check builds the same production export assembly into the test path, renders a generated synthetic pixel fixture, checks separate outputs and impossible caps/overwrite refusal, and independently decodes actual 72/600-DPI capped JPEG/PNG data. Use a new fixture directory for each run. A Windows-targeted build alone does not establish Windows GDI execution or interactive GUI behavior.
