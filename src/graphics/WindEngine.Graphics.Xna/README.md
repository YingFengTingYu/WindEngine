# WindEngine.Graphics.Xna

Use the XNA 4 Reach renderer in your own Windows Phone 7.1 game. The host owns the XNA graphics device, frame loop and presentation. The package includes the driver, the converted WindEngine core and its phone runtime dependencies. It targets `wp71` only.

## Use the package

Add the local package feed to NuGet.Config and reference the version you built. A minimal SDK-style project looks like this.

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>wp71</TargetFramework>
        <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="WindEngine.Graphics.Xna" Version="0.1.0-preview.1" />
    </ItemGroup>
</Project>
```

Set `WP71ReferenceAssemblies` or pass `-p:PhoneRefs=...` to `dotnet build`. Use a directory containing the phone SDK and XNA 4 reference assemblies. The package imports the SDK settings automatically. Keep the standard WindEngine package and other copies of the converted runtime out of this project.

```csharp
using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Xna;

// Call once on the XNA game thread after the Reach device is ready.
static RenderContext CreateRenderer(GraphicsDevice device, IGraphicsDriverHost host)
    => new RenderContext(new XnaGraphicsDriver(device, host));
```

Use a 16-bit depth buffer for meshes. Implement `IXnaOrientationHost` on the host to accept orientation changes. Other hosts support only `RenderDisplayOrientation.Default`. Begin and end each frame through the driver, then let XNA present it. Dispose the render context before releasing the device.

Include the application and all DLLs from `lib/wp71` in the XAP assembly list. Include the license notices from `licenses/` with the application. The phone SDK DLLs stay on the device. Game content, platform services and the XAP entry point belong to your host.

## Build from the WindEngine repository

Run from the repository root with the .NET SDK and `WP71ReferenceAssemblies` configured. Only the source build needs ILBackport.Build.

```powershell
dotnet pack src/graphics/WindEngine.Graphics.Xna -c Release -o artifacts/packages
dotnet build tests/XnaPackageSmoke -c Release
```

The existing `WindEngine.Platforms.WP7` source project references the driver project directly. Games using that host already receive the driver and the converted core.
