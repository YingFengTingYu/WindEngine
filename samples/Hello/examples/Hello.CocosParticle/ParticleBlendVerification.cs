using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using StbImageWriteSharp;
using WindEngine;
using WindEngine.Particles.Cocos;

internal static class ParticleBlendVerification
{
    // R8G8B8A8_UNORM. Array values are the actual render-target or premultiplied texture channels.
    private readonly record struct Rgba(int R, int G, int B, int A)
    {
        internal int Packed => R | G << 8 | B << 16 | A << 24;
        internal static Rgba Read(int p) => new(p & 255, (p >> 8) & 255, (p >> 16) & 255, (int)((uint)p >> 24));
        internal int MaxError(Rgba other) => Math.Max(Math.Max(Math.Abs(R-other.R), Math.Abs(G-other.G)),
            Math.Max(Math.Abs(B-other.B), Math.Abs(A-other.A)));
        public override string ToString() => $"({R},{G},{B},{A})";
    }

    internal static void Run(string output)
    {
        const int width=48, height=48;
        Directory.CreateDirectory(output);
        using var host=new HeadlessHost();
        var driver=new D3D11GraphicsDriver(host,0,false);
        using var render=new RenderContext(driver);
        using var target=driver.CreateRenderTarget(width,height);
        using var white=driver.CreateImage(1,1);
        using var half=driver.CreateImage(1,1);
        driver.SetImageData(white,[new Rgba(255,255,255,255).Packed]);
        driver.SetImageData(half,[new Rgba(48,88,16,128).Packed]);
        using var scope = render.BorrowGraphics(target);
        DrawingContext graphics = scope.Graphics;
        var renderer=new ParticleRenderer(render);
        Rgba[] backgrounds=[new(80,24,64,96),new(35,100,56,160),new(60,30,75,85)];
        var pixels=new int[width*height];
        for(int y=0;y<height;y++) Array.Fill(pixels,backgrounds[y/16].Packed,y*width,width);
        driver.SetImageData(target,pixels);

        int[] factors=[772,771,1];
        driver.BeginFrame(0,RenderSortMode.Deferred,RenderRasterizerMode.Default,null);
        for(int row=0;row<backgrounds.Length;row++)
        {
            for(int col=0;col<factors.Length;col++)
            {
                // One particle per cell. The second row multiplies a half-alpha texel by a half-alpha tint.
                var tint=row switch
                {
                    0=>new Vector4(192,96,32,128)/255f,
                    1=>new Vector4(255,255,255,128)/255f,
                    _=>Vector4.Zero
                };
                var emitter=new ParticleSystem(new ParticleDefinition
                {
                    MaxParticles=1, StartSize=12, StartColor=tint, EndColor=tint,
                    BlendSource=770, BlendDestination=factors[col]
                });
                if(!emitter.AddParticle()) throw new InvalidOperationException("Could not emit the verification particle.");
                renderer.Draw(graphics,emitter,row==1?half:white,Matrix3x2.CreateTranslation(col*16+8,row*16+8));
            }
        }
        driver.EndFrame();
        driver.GetImageData(target,pixels);
        using(var file=File.Create(Path.Combine(output,"d3d11-blends.png")))
            new ImageWriter().WritePng(MemoryMarshal.AsBytes(pixels.AsSpan()).ToArray(),
                width,height,ColorComponents.RedGreenBlueAlpha,file);

        for(int y=0;y<height;y++)
            for(int x=0;x<width;x++)
                if((x%16 is <2 or >13 || y%16 is <2 or >13) && pixels[y*width+x]!=backgrounds[y/16].Packed)
                    throw new InvalidOperationException($"Destination control pixel at ({x},{y}) changed.");

        for(int row=0;row<backgrounds.Length;row++)
        {
            var d=backgrounds[row];
            double a=128/255.0;
            double sourceAlpha=row switch {0=>a,1=>a*a,_=>0};
            double destAlpha=d.A/255.0;
            var premul=row switch {0=>(192*a,96*a,32*a),1=>(48*a,88*a,16*a),_=>(0d,0d,0d)};
            for(int col=0;col<factors.Length;col++)
            {
                int factor=factors[col];
                double fd=factor switch {772=>destAlpha,771=>1-sourceAlpha,_=>1};
                double outAlpha=factor switch
                {
                    772=>sourceAlpha*sourceAlpha+destAlpha*destAlpha,
                    771=>sourceAlpha+destAlpha*(1-sourceAlpha),
                    _=>destAlpha
                };
                static int Unorm(double c)=>(int)Math.Round(Math.Clamp(c,0,255));
                var expected=new Rgba(Unorm(premul.Item1+d.R*fd), Unorm(premul.Item2+d.G*fd),
                    Unorm(premul.Item3+d.B*fd), Unorm(255*outAlpha));
                var center=Rgba.Read(pixels[(row*16+8)*width+col*16+8]);
                int maxError=0;
                for(int y=4;y<12;y++)
                    for(int x=4;x<12;x++)
                        maxError=Math.Max(maxError,expected.MaxError(Rgba.Read(pixels[(row*16+y)*width+col*16+x])));
                Console.WriteLine($"row={row} factors=770/{factor} destination={d} expected={expected} read={center} maxError={maxError}");
                int tolerance=row==2 && factor!=772 ? 0 : 1;
                if(maxError>tolerance)throw new InvalidOperationException("D3D11 particle blend readback exceeds the allowed RGBA8 error.");
            }
        }
    }
}
