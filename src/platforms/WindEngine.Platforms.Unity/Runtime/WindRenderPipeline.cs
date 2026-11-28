using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WindEngine.Platforms.Unity;

[CreateAssetMenu(menuName = "Rendering/WindEngine Player Pipeline")]
public sealed class WindRenderPipeline : RenderPipelineAsset
{
    public override string renderPipelineShaderTag => "WindEngine";
    protected override RenderPipeline CreatePipeline() => new Pipeline();

    private sealed class Pipeline : RenderPipeline
    {
        private readonly CommandBuffer commands = new() { name = "Present WindEngine frame" };
        private readonly Material present = new(UnityEngine.Resources.Load<Shader>("WindEngine/Present"));
        private readonly MaterialPropertyBlock properties = new();
        protected override void Render(ScriptableRenderContext context, List<Camera> cameras)
        {
            BeginContextRendering(context, cameras);
            foreach (var camera in cameras)
            {
                BeginCameraRendering(context, camera);
                context.SetupCameraProperties(camera);
                var destination = camera.targetTexture
                    ? new RenderTargetIdentifier(camera.targetTexture)
                    : new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
                commands.SetRenderTarget(destination);
                if (camera.TryGetComponent<WindEngineHost>(out var host) && host.FrameTexture)
                {
                    properties.SetTexture("_MainTex", host.FrameTexture);
                    properties.SetFloat("_WindClipY", GL.GetGPUProjectionMatrix(Matrix4x4.identity, camera.targetTexture != null).m11);
                    commands.SetViewport(camera.pixelRect);
                    commands.DrawProcedural(Matrix4x4.identity, present, 0, MeshTopology.Triangles, 3, 1, properties);
                }
                else
                {
                    commands.ClearRenderTarget(false, true, UnityEngine.Color.black);
                }
                context.ExecuteCommandBuffer(commands);
                commands.Clear();
                EndCameraRendering(context, camera);
                context.Submit();
            }
            EndContextRendering(context, cameras);
        }
        protected override void Dispose(bool disposing)
        {
            commands.Release();
            UnityEngine.Object.Destroy(present);
            base.Dispose(disposing);
        }
    }
}
