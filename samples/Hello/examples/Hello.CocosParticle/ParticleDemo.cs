using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Particles.Cocos;

internal sealed class ParticleDemo : IDisposable
{
    private readonly ResourceLease<ParticleAsset>[] leases;
    private readonly ParticleSystem[] systems;
    private readonly ParticleRenderer renderer;
    private readonly Matrix3x2 camera = Matrix3x2.CreateScale(1, -1) * Matrix3x2.CreateTranslation(0, 540);
    public static readonly string[] Names = ["Rain", "Snow", "Firework"];
    public int Selected { get; private set; }
    public ParticleSystem Current => systems[Selected];
    private float elapsed;

    public ParticleDemo(RenderContext render, ResourceManager resources)
    {
        leases = new ResourceLease<ParticleAsset>[Names.Length];
        systems = new ParticleSystem[Names.Length];
        try
        {
            renderer = new(render);
            for (int index = 0; index < Names.Length; index++)
            {
                leases[index] = resources.Get<ParticleAsset>(new ResourceId("cocos-original", Names[index])).Load();
                systems[index] = leases[index].Value.CreateSystem((uint)(1701 + index));
                // Same scene-level positioning as a game calling setPosition after loading a plist.
                systems[index].Position = index == 2 ? new(480, 270) : new(480, 540);
            }
        }
        catch { Dispose(); throw; }
    }

    public void Select(int index)
    {
        Selected = index;
        elapsed = 0;
        Current.Reset((uint)(1701 + index));
    }

    public void Update(float seconds, bool cycle)
    {
        elapsed += seconds;
        if (cycle && elapsed >= 6) { Select((Selected + 1) % systems.Length); }
        Current.Update(seconds);
        if (cycle && Current.IsFinished) { Current.Reset(); }
    }

    public void Draw(DrawingContext graphics)
    {
        graphics.Clear(new Color(13, 22, 39));
        renderer.Draw(graphics, Current, leases[Selected].Value.Texture, camera);
    }

    public void Dispose()
    {
        foreach (ResourceLease<ParticleAsset> lease in leases) { lease?.Dispose(); }
    }
}
