using static WindEngine.Graphics.Metal.ObjC;

namespace WindEngine.Graphics.Metal;

// MTL4CommandBuffer does not retain referenced objects or perform automatic hazard tracking.
// The upload ring owns this submission through its shared-event signal, including temporary blit buffers.
internal sealed class Metal4Submission : IDisposable
{
    private readonly nint allocator, residency, device;
    private readonly HashSet<nint> references = [];
    private nint vertex, fragment, compute;

    internal Metal4Submission(nint device, nint commandBuffer)
    {
        this.device = device;
        allocator = Require(Send(device, Sel("newCommandAllocator")), "command allocator");
        residency = Create("MTLResidencySetDescriptor", "newResidencySetWithDescriptor:error:");
        Send(commandBuffer, Sel("beginCommandBufferWithAllocator:"), allocator);
        Send(commandBuffer, Sel("useResidencySet:"), residency);
    }

    private unsafe nint Create(string descriptor, string selector, bool table = false)
    {
        nint desc = New(descriptor);
        try
        {
            if (table)
            {
                Send(desc, Sel("setMaxBufferBindCount:"), 31);
                Send(desc, Sel("setMaxTextureBindCount:"), 128);
                Send(desc, Sel("setMaxSamplerStateBindCount:"), 16);
                SetBool(desc, Sel("setInitializeBindings:"), 1);
            }
            nint error = 0;
            nint result = Send(device, Sel(selector), desc, (nint)(&error));
            return result != 0 ? result : throw new InvalidOperationException($"{descriptor} failed: {Error(error)?.LocalizedDescription}");
        }
        finally { objc_release(desc); }
    }

    internal void Keep(nint obj, bool allocation = false)
    {
        if (obj == 0 || !references.Add(obj)) return;
        objc_retain(obj);
        if (allocation) Send(residency, Sel("addAllocation:"), obj);
    }

    internal void UseAttachments(nint pass)
    {
        nint colors = Send(pass, Sel("colorAttachments"));
        for (int i = 0; i < 4; i++)
        {
            nint color = Send(colors, Sel("objectAtIndexedSubscript:"), i);
            Keep(Send(color, Sel("texture")), true);
            Keep(Send(color, Sel("resolveTexture")), true);
        }
        Keep(Send(Send(pass, Sel("depthAttachment")), Sel("texture")), true);
    }

    internal static void Barrier(nint encoder)
    {
        // Pass boundaries include render-to-sample, compute-to-blit and writes from preceding submissions.
        Send(encoder, Sel("barrierAfterQueueStages:beforeStages:visibilityOptions:"), nint.MaxValue, nint.MaxValue, 1);
    }

    internal nint BindTable(nint encoder, int stage)
    {
        ref nint table = ref (stage == 1 ? ref vertex : ref stage == 2 ? ref fragment : ref compute);
        if (table == 0) table = Create("MTL4ArgumentTableDescriptor", "newArgumentTableWithDescriptor:error:", true);
        if (stage == 0) Send(encoder, Sel("setArgumentTable:"), table);
        else Send(encoder, Sel("setArgumentTable:atStages:"), table, stage);
        return table;
    }

    internal void Bind(nint table, MetalBuffer buffer, nuint offset, nuint index)
    {
        Keep(buffer.Handle, true);
        Send(table, Sel("setAddress:atIndex:"), buffer.Address + (nint)offset, (nint)index);
    }

    internal void Bind(nint table, MetalNativeTexture texture, nuint index)
    {
        Keep(texture.Handle, true);
        Send(table, Sel("setTexture:atIndex:"), Send(texture.Handle, Sel("gpuResourceID")), (nint)index);
    }

    internal void Bind(nint table, MetalSamplerState sampler, nuint index)
    {
        Keep(sampler.Handle);
        Send(table, Sel("setSamplerState:atIndex:"), Send(sampler.Handle, Sel("gpuResourceID")), (nint)index);
    }

    internal void Finish(nint commands)
    {
        Send(residency, Sel("commit"));
        Send(commands, Sel("endCommandBuffer"));
    }

    public void Dispose()
    {
        foreach (nint obj in references) objc_release(obj);
        objc_release(residency);
        objc_release(allocator);
        objc_release(vertex);
        objc_release(fragment);
        objc_release(compute);
    }
}
