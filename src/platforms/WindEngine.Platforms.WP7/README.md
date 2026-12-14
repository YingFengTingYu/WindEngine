# Windows Phone 7.1 and XNA 4

This experimental platform builds as `wp71` against the phone SDK assemblies. `XnaGame` owns the game loop, Reach graphics device, render context and phone input. The same DLL contains `XnaGraphicsDriver`. Its device takes WindEngine triangle batches, binds XNA textures or a single render target, and submits `VertexPositionColorTexture` vertices through `BasicEffect` and `DrawUserPrimitives`.

The platform compiles directly against Windows Phone 7.1 references with unsafe code disabled. The build creates a separate .NET 10 Core input under `artifacts/wp7/modern`, with `WindEngineWP7` enabled for the stream and geometry adaptations. The ILBackport CLI converts the subset specified by `Core.json`. Its phone runtime provides managed arrays and checked byte offsets for supported pointer operations, including calls across the font library boundary.

## Build on Windows

Install PowerShell 7 and the .NET 10 SDK. Supply the Windows Phone 7.1 SDK reference assemblies, including the XNA 4 phone libraries, in one directory. See `Phone.props` for the required files. The project restores [ILBackport.Build 0.1.0-preview.2](https://www.nuget.org/packages/ILBackport.Build/0.1.0-preview.2) as a private build dependency from NuGet. No ILBackport checkout is needed.

Run this from the WindEngine root, replacing the reference path with your SDK directory.

```powershell
pwsh ./tests/WP7Smoke/Build-Xap.ps1 -PhoneRefs 'C:\sdk\wp71\refs'
```

You can also set `WP71ReferenceAssemblies` in the environment. The script checks all nine application assemblies against the phone references, copies runtime license notices and writes `artifacts/wp7/WP7Smoke.xap`. The project is opt-in and independent of desktop graphics backends.

## What is covered

* For synchronous catalog reads, pass `TitleContainer.OpenStream` to `ResourceManager`, register `BinaryResourceLoader` and mount the catalog by logical name. Include the original catalog and hash-named bundles under `wind-assets/` in the XAP. This build requires a stream factory and seekable input. It has no default desktop filesystem lookup. The smoke game itself uses a generated texture.
* For text, register `FontAssetLoader` on the same resource manager and mount `engine.catalog` as `engine`. Use `new FontCatalog(context, resources)`, call `SetCulture` and create a font with `Create(14)`. `DrawingContext.DrawStringMatrix` uses the engine's font selection, shaping and glyph atlas. The converted TrueType library supplies glyph coverage. XNA draws the textured triangles. Dispose the font catalog before the resource manager. Supply the catalog and matching bundles in your own app.
* Landscape 800 × 480, XNA update and draw, TouchPanel snapshots, and Back edges.
* WindEngine `DrawingContext`, textured and solid triangles, one off-screen target, premultiplied alpha, texture transfers and presentation. The driver supports normal, additive and screen blending. The sample tests normal blending.
* The smoke test uses a generated 4 × 4 texture, a 320 × 192 panel, a translucent overlay, moving bars, and a white touch marker. It reads seven single texels twice for assertions. Readbacks do not feed rendering.

The smoke game checks graphics and input only. The profile omits the full application host, font style JSON conversion, general archive deployment and audio. The packaged decoders support selected formats. Color and SVG font coverage needs separate validation. Custom effects, compute, multiple color targets, hardware scissor state and several blend modes are unsupported.

## WPR check

Use a fresh offline Windows sandbox with networking disabled for each run. [WPR 0.2.21](https://github.com/Bubbleshum/WPR/releases/tag/v0.2.21) can send application details and diagnostic reports to its Hub. Use ordinary **Play**. Import the unmodified XAP with **+**, select WindEngine, and check that the bars animate. After the first two seconds, drag the marker into both outer quarters of the screen. Press Escape to send Back and return to the launcher.

The sample records `Beacon.txt` in the application’s isolated storage. Give the checker the sandbox's WPR data directory containing `AppData` and `IsolatedStore`.

```powershell
pwsh ./tests/WP7Smoke/Test-WprResult.ps1 -WprData $wprData
```

The checker compares the XAP SHA256 and nine DLLs with WPR's saved originals before checking both pixel sets, frame progression, motion and Back. WPR patches assemblies for its Windows compatibility runtime. This check does not establish compatibility with the original phone runtime.

On Windows, WPR 0.2.21 reported an assembly load context unload failure after returning to the launcher. A second start in the same process still rendered, but input stopped responding. Restart WPR between runs. The original Microsoft emulator and phone hardware remain untested.
