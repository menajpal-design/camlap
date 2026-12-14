# Windows selected paper shadow
Open a scan in the document editor and select **হালকা ছায়া কমান • নতুন PNG**. The dialog uses the current unfiltered editor page as its source. Drag a rectangle or enter its edges as percentages. Apply one bounded correction at a time; undo returns to the original preview, reset also resets the selection. Export is always a different PNG, never inserted into the vault. Existing files cannot be overwritten.

The tool modifies only continuous, opaque, nearly neutral light-gray pixels inside the region, lifts RGB channels by equal amounts, and feathers the selection boundary. Dark ink and colorful marks are excluded, and nearby brighter paper can veto lifting a mid-gray pencil stroke. No pixels are borrowed or fabricated. An opaque dark/colored selection without enough eligible paper is refused. Marks that are visually indistinguishable from light-gray paper cannot always be separated; preview before exporting. This does not remove fingers or reveal covered text and is not AI-based restoration. Limits: 12 MP source page, a region of at least 16 × 16 pixels and at most 2 MP.

Portable production-kernel test (synthetic drawn marks, nothing personal):

    dotnet run --project desktop/tests/manual-shadow/ManualShadowSmoke.csproj

Windows GDI adapter test (requires an actual Windows .NET 8 Desktop runtime, use a nonexistent target path):

    dotnet run --project desktop/tests/manual-shadow/ManualShadowSmoke.csproj -p:ShadowNativeTests=true -- shadow-result.png

This checks that the independent PNG readback matches every expected pixel, including untouched pixels outside the selected rectangle. The Windows app and adapter can also be compiled on a non-Windows machine with `-p:EnableWindowsTargeting=true`.
