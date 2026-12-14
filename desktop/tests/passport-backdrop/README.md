# Windows passport solid-backdrop correction
Passport Studio opens with the existing backdrop visible. For a plain, evenly lit wall, select **মুখ, চুল ও পোশাক চিহ্নিত করুন**, then click an ordered outline just outside the entire person, including the shoulders and bottom edge of clothing. Keep empty backdrop across the top. Undo removes the most recent point. Apply the outline, choose a preset or custom color, and inspect the framed preview before export. **আসল** restores the original backdrop without changing framing. New import and rotation reset the outline. A4 dimensions, print layout and Last Size settings are unchanged.

The algorithm samples the top border, refuses weak/mixed backdrop evidence, and clears alpha only on nearby-color pixels connected to an outside image border. No pixels inside the outline are recolored or given a new alpha. The safe backdrop route also disables synthetic suit overlays. This is manual color-key protection, not AI face recognition or learned matting. A flat backdrop, accurate outline, and margin above the head are needed; stray hair or clothing outside the outline is not guaranteed protected. A small halo can remain along the outline. A portrait may still be cropped or resampled to fit the chosen print dimensions. This does not certify official photo acceptance.

This path imports bounded JPG/PNG (32 MiB/24 MP input, scaled to at most 1600 px for Passport Studio). No models, uploads, or third-party portrait imagery are used.

## Smoke tests
The portable test builds a synthetic color-field portrait with no real identity, including same-color clothing and an enclosed matching patch. It checks source bytes, mask RGB/alpha, clothing/hair/face samples, ambiguous scenes, and a self-crossing outline.

    dotnet run --project desktop/tests/passport-backdrop/PassportBackdropSmoke.csproj

Run the GDI+ sample on Windows to additionally verify production cutout/render, arbitrary replacement color, and suit exclusion. Compiling the test elsewhere does not execute GDI+.

    dotnet run --project desktop/tests/passport-backdrop/PassportBackdropSmoke.csproj -p:PortraitNativeTests=true
