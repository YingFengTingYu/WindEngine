# Windows Phone 7.1 and XNA 4

This experimental platform builds as `wp71` against the phone SDK assemblies. `XnaGame` owns the game loop, Reach graphics device, render context and phone input. The same DLL contains `XnaGraphicsDriver`. Its device takes WindEngine triangle batches, binds XNA textures or a single render target, and submits `VertexPositionColorTexture` vertices through `BasicEffect` and `DrawUserPrimitives`.

The platform compiles directly against Windows Phone 7.1 references with unsafe code disabled. It references the ordinary Core project as a build input and sets `<ILBackportTarget>wp7</ILBackportTarget>`. ILBackport builds the unmodified .NET 10 library under the host's intermediate directory, resolves its dependencies from restore and converts the assembly. Only the converted copy grants this XNA host access to internal drawing APIs. The phone driver reads triangle vertices through the generated indexed accessor.

## Hosting an application

Use `XnaGame` for a drawing callback, or derive from `XnaApplicationGame` to run an existing `WindEngine.App.Application`. Set the XAP entry point to your public game class and pass the supplied services to the application constructor.

```csharp
using WindEngine.App;
using WindEngine.Platforms.WP7;

public sealed class PhoneGame : XnaApplicationGame
{
    protected override Application CreateApplication(AppHostServices services)
        => new MyApplication(services);
}
```

`XnaHost` owns the graphics device, input and presentation. The application owns its render context and runs one `Tick` per active XNA draw. The host forwards activation changes, exits on Back or an application exit request, and disposes the application before releasing audio and graphics.

The application receives `TitleContainer.OpenStream` for packaged resources, the current UI language, isolated storage for user data and settings, and two game-thread PCM queues for effects and music. Include the catalogs and bundles under `wind-assets/` in the XAP. Background preparation and scheduled PCM output are unavailable. `Core.wp7.json` exports the inline array layout of `InputGamePadFrame` for separately converted input consumers.

## Build on Windows

Install PowerShell 7 and the .NET 10 SDK. Supply the Windows Phone 7.1 SDK reference assemblies, including the XNA 4 phone libraries, in one directory. See `Phone.props` for the required files.

The project restores [ILBackport.Build 0.1.0-preview.22](https://www.nuget.org/packages/ILBackport.Build/0.1.0-preview.22) from NuGet as a private build dependency. You can build directly from this checkout with the phone SDK references. The WP7 target resolves the Core dependencies from NuGet restore and checks that the resulting assemblies are safe for the phone.

Run this from the WindEngine root, replacing the reference path with your SDK directory.

```powershell
pwsh ./tests/WP7Smoke/Build-Xap.ps1 -PhoneRefs 'C:\sdk\wp71\refs'
```

You can also set `WP71ReferenceAssemblies` in the environment. The script checks all twelve application assemblies against the phone references, copies runtime license notices and writes `artifacts/wp7/WP7Smoke.xap`. The project is opt-in and independent of desktop graphics backends.

The script packages the SDK template `AppManifest.xml` as `AppManifest.xaml` so WPR can read the entry point directly. It sorts entries and fixes ZIP timestamps. Building twice with the same inputs should print `ILBackport cached WP7` on the second run and yield the same XAP hash. To review managed signature changes, check `OmittedMembers` and `SpanReturns` in the platform project's `obj/Release/wp71/ilbackport/phone/WindEngine.dll.report.json`.

## What is covered

* For synchronous catalog reads, pass `TitleContainer.OpenStream` to `ResourceManager` or assign it to `AppHostServices.OpenResourceFile`. Register `BinaryResourceLoader` and mount the catalog by logical name. Include the original catalog and hash-named bundles under `wind-assets/` in the XAP. The smoke game checks independent cursors on two packaged streams before drawing a generated texture.
* With a stream provider the engine skips desktop directory discovery. For hosts with an accessible filesystem, the converted library can also use an explicit `ILBackport.PhonePaths.BaseDirectory`. Archive reads borrow the seekable stream, lock it, read at the requested offset and restore its position. Setting a path does not grant file permissions.
* For text, register `FontAssetLoader` on the same resource manager and mount `engine.catalog` as `engine`. Use `new FontCatalog(context, resources)`, call `SetCulture` and create a font with `Create(14)`. `DrawingContext.DrawStringMatrix` uses the engine's font selection, shaping and glyph atlas. The converted TrueType library supplies glyph coverage. XNA draws the textured triangles. Dispose the font catalog before the resource manager. Supply the catalog and matching bundles in your own app.
* Landscape 800 × 480, XNA update and draw, TouchPanel snapshots, and Back edges.
* WindEngine `DrawingContext`, textured and solid triangles, one off-screen target, premultiplied alpha, texture transfers and presentation. The driver supports normal, additive and screen blending. The sample tests normal blending.
* The smoke test uses a generated 4 × 4 texture, a 320 × 192 panel, a translucent overlay, moving bars, and a white touch marker. It reads seven single texels twice for assertions. Readbacks do not feed rendering.

Conversion checks the whole Core assembly. The verified phone DLL list, compatibility reports and cache record are in the platform project's `obj/Release/wp71/ilbackport/phone` directory. The tool analyzes allocation, pinning and alias patterns. The bundled phone JSON, image and font libraries have limited API coverage. The smoke game covers the XNA host, input and packaged streams. It does not test every Core API, audio output, archive deployment or color and SVG fonts. Custom effects, compute, multiple color targets, hardware scissor state and several blend modes are unsupported.

## WPR check

Use a fresh offline Windows sandbox with networking disabled for each run. [WPR 0.2.21](https://github.com/Bubbleshum/WPR/releases/tag/v0.2.21) can send application details and diagnostic reports to its Hub. Use ordinary **Play**. Import the unmodified XAP with **+**, select WindEngine, and check that the bars animate. After the first two seconds, drag the marker into both outer quarters of the screen. Press Escape to send Back and return to the launcher.

The sample records `Beacon.txt` in the application’s isolated storage. Give the checker the sandbox's WPR data directory containing `AppData` and `IsolatedStore`.

```powershell
pwsh ./tests/WP7Smoke/Test-WprResult.ps1 -WprData $wprData
```

The checker validates the packaged entry point and assembly list, then compares the XAP SHA256 and twelve DLLs with WPR's saved originals before checking the stream result, both pixel sets, frame progression, motion and Back. WPR patches assemblies for its Windows compatibility runtime. This check does not establish compatibility with the original phone runtime.

On Windows, WPR 0.2.21 reported an assembly load context unload failure after returning to the launcher. A second start in the same process still rendered, but input stopped responding. Restart WPR between runs. The original Microsoft emulator and phone hardware remain untested.
