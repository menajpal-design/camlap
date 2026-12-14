# Windows document whitening regression

Run from the repository root on .NET 8:

```console
dotnet run --project desktop/tests/whitening/WhiteningSmoke.csproj
```

The host test uses a fixture modeled on the Android regression: dark gradient
and hard-shadow paper, synthetic Bengali and English Noto lettering, faint
pencil strokes and red/blue stamp patches. It checks the Windows C# algorithm
against explicit background and foreground thresholds, including the dark edge
of the hard shadow. It also checks transparent padding, alpha, preserved source
pixels, true neutral edit settings and optional manual brightness/contrast.

Windows automatically builds the GDI+ test as well. It runs the real
`NativeEngine.ApplyDocFilter` and `ApplyDocFilterWithAdjust` entry points for
Magic Color and Soft White, verifies source pixels and filtered dimensions/DPI,
then round-trips a PNG. To compile (not run) that target from another platform:

```console
dotnet build desktop/tests/whitening/WhiteningSmoke.csproj -p:WhiteningWindowsTests=true -p:EnableWindowsTargeting=true
```

The two document modes now estimate a local paper surface from a sample whose
long edge is at most 680 px. Only the illumination estimate uses the scaled
sample; the corrected output is processed at the input bitmap's full dimensions.
Both modes preserve the same existing numeric IDs as Magic Color and Lighten
(the latter is now labeled Soft White). The ID Studio retains its existing photo
enhancement to avoid visually bleaching the ID portrait. The source bitmap
remains untouched. Other editor filters remain on their original processing
paths.

This does not reconstruct occluded text, remove fingers, perform AI inpainting,
or eliminate the existing source import size cap. Existing document filter
settings retain IDs/slider values but those two modes can render differently
when reopened. Synthetic thresholds are not proof of behavior on every real
paper, printed pastel surface, portrait or scanner/camera device.

## Original-size edited JPG/PNG

Windows Tools → **মূল রেজোলিউশনে এডিট** selects a single source file outside
the current vault-document editing workflow. It keeps that exact source open
read-only, checks encoded JPEG/PNG dimensions and size before GDI+ decodes,
then applies Magic Color or Soft White and the brightness/contrast values.
It does not take the editor's proxy bitmap or silently carry over its crop,
manual rotation, masks or other edits.

The output is a different, newly named JPG or PNG and retains the oriented
native pixel dimensions. EXIF orientations 1–8 are normalized into pixels;
usable source DPI is carried into the output (axes swap when needed). PNG
keeps alpha; JPG composites alpha onto white. This is a re-encoded edited
image, not an original copy or a metadata-preserving export. Limits are
32 MiB encoded input, 24 MP decoded and 12,000 pixels per side. One image is
processed at a time, not a resident batch. This does not change the editor
proxy size, image or vault storage format, or support original-resolution
crop/PDF/annotations.

The same smoke command first verifies header limits and malformed declarations
on any host. Windows additionally checks the production filter+save pipeline
by reopening a 2200×1700 edited paper fixture (above the current editor cap),
checking paper, both scripts, pencil and stamps, JPEG/PNG, alpha, usable DPI,
EXIF orientation, no existing-file overwrite and unchanged source bytes.
