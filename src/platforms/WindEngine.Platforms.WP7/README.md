# Windows Phone 7.1 and XNA 4

This experimental `wp71` host uses [WindEngine.Graphics.Xna](../../graphics/WindEngine.Graphics.Xna/README.md) for XNA 4 Reach rendering. Use `XnaGame` for a drawing callback or `XnaApplicationGame` for a WindEngine application. Set the XAP entry point to your public game class.

The host remains a source project. It references the graphics project automatically. If your code names `XnaGraphicsDriver`, import `WindEngine.Graphics.Xna`. Add `WindEngine.Graphics.Xna.dll` to existing XAP manifests. Games with their own XNA host can use the graphics package alone.

```csharp
using WindEngine.App;
using WindEngine.Platforms.WP7;

public sealed class PhoneGame : XnaApplicationGame
{
    protected override Application CreateApplication(AppHostServices services)
        => new MyApplication(services);
}
```

## Build and package on Windows

Install PowerShell 7.6 or later and the .NET 10 SDK. Put the WP7.1 SDK and phone XNA reference assemblies in one directory. The full smoke build also needs Microsoft.Phone and Microsoft.Devices.Sensors.

```powershell
pwsh ./tests/WP7Smoke/Build-Xap.ps1 -PhoneRefs 'C:\sdk\wp71\refs'
```

Alternatively set `WP71ReferenceAssemblies`. The script produces `artifacts/wp7/WP7Smoke.xap` with the assemblies in [AppManifest.xml](../../../tests/WP7Smoke/AppManifest.xml), the original license notices, an XNA entry point in `AppManifest.xaml`, engine resources and two icons. It fixes ZIP timestamps and entry order for repeatable builds.

* Import `Phone.props` and reference the platform project from your entry project. The graphics project uses ILBackport.Build 0.1.0-preview.22 to convert the .NET 10 Core and its dependencies under its own `obj/Release/wp71/ilbackport/phone`. The converted Core grants internal access to both the graphics driver and the platform host. Only the WP7 conversion input includes [PhoneMeshDriver.cs](../../WindEngine/Compatibility/WP7/PhoneMeshDriver.cs), which implements the read-only matrix interface methods before ILBackport removes their C# markers.
* For gravity, browser tasks and system reminders, build the project graph with `-p:WindEngineWP7PhoneServices=true`. The smoke packaging script passes this flag. Existing projects that use the stock ILBackport verifier can keep the default build without those three services. The stock verifier CLI omits two phone libraries. For the expanded build run `Test-PhoneAssemblies.ps1` as shown in the packaging script. It invokes the pinned package's verifier with the framework references from `Phone.props`. Keep the SDK DLLs out of the XAP.
* Import `PhoneContent.targets` in the entry project and run `WindEngineStagePhoneContent` with a fresh `WindEnginePhoneStage` directory. The target uses the shared asset collection step. The smoke script accepts `-Assets` pointing to a flat directory of catalogs and bundles. If it contains `engine.catalog` it supplies the complete installation. Otherwise the engine files come from `assets/compiled`. The offline smoke build checks hashes and the presence and length of every listed bundle. Include any game-specific license notices in your own XAP.
* Pass `-IconSource` or both `-IconBackground` and `-IconForeground` to the smoke script. The entry project uses WindEngine.Build to generate the manifest and both shell icons. The standalone `New-PhoneIcons.ps1` wrapper invokes the same WindPack wp7 target. The default smoke icon uses the sample artwork.

## Application services

The host runs one application tick per active draw. XNA updates queue touch and physical key changes for ordered delivery. Drawing-only games can poll snapshots. Back first reaches the current UI, then exits if unhandled. Both landscape orientations are enabled by default. Set `SupportedOrientations` before startup or call the graphics driver's `ApplyScreenChanges()` after a runtime change. The application receives actual back-buffer size changes before ticking.

* The Guide keyboard edits a whole string. A cancelled or stale reply leaves the field alone. Exception messages and external links share a game-thread queue with the keyboard. System clipboard writes are best effort. Paste reads the app's local copy because WP7 blocks system clipboard reads.
* Declare `ID_CAP_MICROPHONE` for foreground mono PCM capture. Audio playback uses two game-thread PCM queues. Scheduled PCM output is unavailable.
* With phone services enabled, set `EnableGravity = true` and declare `ID_CAP_SENSORS`. The host prefers Motion, falls back to the accelerometer, rotates readings into screen space and releases sensors on deactivation.
* External links use `WebBrowserTask`. System reminders use the reserved `WindEngine.` name prefix. Replacing the list preserves unrelated actions. The system can reject a request, for example when out of slots. The host consumes the `windReminder` payload when the shell supplies it in XNA launch parameters. Test both cold launch and resume on the target device.

## Assets and rendering

Keep catalogs and hash-named bundles directly under `wind-assets/` in the XAP. The XAP is the distribution unit. No inner `Game.content` archive is required. `PhoneAssetStorage` opens independent seekable streams. `EnableBackgroundPreparation` defaults to true and can be disabled before startup. GPU uploads stay on the game thread.

For optional on-demand bundles, declare `ID_CAP_NETWORKING` and use the host's `Assets` storage. Mount trusted catalogs from the XAP, then await `Assets.PrepareAsync(package, bundleNames, directory, cancellation, imports)` before loading the resources. The HTTP(S) directory must end in a slash and serve the requested and imported bundles by hash. The host resolves dependencies, skips installed files and publishes verified downloads in isolated storage. Catalog updates, eviction and a general filesystem texture cache remain outside this adapter.

For fonts, register `FontAssetLoader`, mount `engine.catalog` as `engine`, and construct `FontCatalog(context, resources)`. Call `SetCulture` and `Create(14)`. Dispose the font catalog before the resource manager.

* The driver supports one color target, premultiplied normal, additive, screen, multiply and source/destination alpha blending. Reach uses channel masks and extra passes for the last two. Axis-aligned, single-sample textured quads can use hardware scissoring. Transformed clips use Core geometry clipping.
* Textures are limited to 2048 pixels per axis. Native uploads include RGBA8888, RGB565, ARGB4444, ARGB1555 and BC1/2/3. Mip chains must be complete and power-of-two. Compressed base levels must also align to 4 × 4 blocks. Unsupported layouts use Core fallback. Editing a packed mutable texture promotes it to RGBA.
* Scene targets request 4× MSAA when enabled and fall back to 1×. The back buffer and ordinary targets allocate 16-bit depth. Static and dynamic unlit meshes use local 16-bit indices, one transform per draw, and opaque, masked or depth-tested blended materials. Full power-of-two textures wrap. Atlas regions and non-power-of-two textures clamp. The driver provides mesh rendering independently of the optional Models assembly.
* Custom shaders, compute, multiple color attachments, hardware instancing and GPU skinning are unavailable.

## Smoke coverage

The smoke game checks two independent XAP cursors and a worker read. First-frame pixel assertions cover blends with translucent destinations and overlapping triangles, clip edges, packed textures and partial edits, mip layout, BC sampling, depth, dynamic meshes and scene readback. It then animates a 320 × 192 panel and checks seven texels at two points. These readbacks never feed presentation. The smoke game does not open the microphone, launch a browser or schedule a reminder.

## WPR check

Use a fresh offline Windows sandbox with networking disabled for each run. [WPR 0.2.21](https://github.com/Bubbleshum/WPR/releases/tag/v0.2.21) can send application details and diagnostic reports to its Hub. Use ordinary **Play**. Import the unmodified XAP with **+**, select WindEngine, and check that the bars animate. After the first two seconds, drag the marker into both outer quarters of the screen. Press Escape to send Back and return to the launcher.

The sample records `Beacon.txt` in the application’s isolated storage. Give the checker the sandbox's WPR data directory containing `AppData` and `IsolatedStore`.

```powershell
pwsh ./tests/WP7Smoke/Test-WprResult.ps1 -WprData $wprData
```

The checker validates the packaged entry point and assembly list, then compares the XAP SHA256 and all packaged DLLs with WPR's saved originals before checking stream and graphics results, both pixel sets, frame progression, motion and Back. WPR patches assemblies for its Windows compatibility runtime. This check does not establish compatibility with the original phone runtime.

On Windows, WPR 0.2.21 reported an assembly load context unload failure after returning to the launcher. A second start in the same process still rendered, but input stopped responding. Restart WPR between runs. The original Microsoft emulator and phone hardware remain untested.
