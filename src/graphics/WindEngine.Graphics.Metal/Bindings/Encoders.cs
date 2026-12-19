using static WindEngine.Graphics.Metal.ObjC;

namespace WindEngine.Graphics.Metal;

internal abstract class MetalEncoder : MetalObject
{
    protected MetalEncoder(nint obj, bool modern) : base(obj)
    {
        if (modern) Metal4Submission.Barrier(obj);
    }
    internal void EndEncoding() => Get("endEncoding");
}

internal sealed class MetalRenderCommandEncoder(nint obj, Metal4Submission? modern) : MetalEncoder(obj, modern != null)
{
    private readonly nint vertex = modern?.BindTable(obj, 1) ?? 0;
    private readonly nint fragment = modern?.BindTable(obj, 2) ?? 0;

    internal void SetRenderPipelineState(MetalRenderPipelineState state)
    {
        modern?.Keep(state.Handle);
        Set("setRenderPipelineState:", state.Handle);
    }

    internal void SetDepthStencilState(MetalDepthStencilState state)
    {
        modern?.Keep(state.Handle);
        Set("setDepthStencilState:", state.Handle);
    }

    internal void SetViewport(MTLViewport viewport) => ObjC.SetViewport(Handle, Sel("setViewport:"), viewport);
    internal void SetScissorRect(MTLScissorRect rect) => SetScissor(Handle, Sel("setScissorRect:"), rect);
    internal void SetVertexBytes(nint data, nuint size, nuint index) => Send(Handle, Sel("setVertexBytes:length:atIndex:"), data, (nint)size, (nint)index);
    internal void SetFragmentBytes(nint data, nuint size, nuint index) => Send(Handle, Sel("setFragmentBytes:length:atIndex:"), data, (nint)size, (nint)index);
    internal void SetVertexBuffer(MetalBuffer buffer, nuint offset, nuint index)
    {
        if (modern != null) modern.Bind(vertex, buffer, offset, index);
        else Send(Handle, Sel("setVertexBuffer:offset:atIndex:"), buffer.Handle, (nint)offset, (nint)index);
    }

    internal void SetFragmentBuffer(MetalBuffer buffer, nuint offset, nuint index)
    {
        if (modern != null) modern.Bind(fragment, buffer, offset, index);
        else Send(Handle, Sel("setFragmentBuffer:offset:atIndex:"), buffer.Handle, (nint)offset, (nint)index);
    }

    internal void SetFragmentTexture(MetalNativeTexture texture, nuint index)
    {
        if (modern != null) modern.Bind(fragment, texture, index);
        else Send(Handle, Sel("setFragmentTexture:atIndex:"), texture.Handle, (nint)index);
    }

    internal void SetFragmentSamplerState(MetalSamplerState sampler, nuint index)
    {
        if (modern != null) modern.Bind(fragment, sampler, index);
        else Send(Handle, Sel("setFragmentSamplerState:atIndex:"), sampler.Handle, (nint)index);
    }

    internal void DrawPrimitives(MTLPrimitiveType type, nuint start, nuint count) =>
        Send(Handle, Sel("drawPrimitives:vertexStart:vertexCount:"), (nint)type, (nint)start, (nint)count);

    internal void DrawIndexedPrimitives(MTLPrimitiveType type, nuint count, MTLIndexType format, MetalBuffer indices, nuint offset, nuint instances = 1)
    {
        if (modern != null)
        {
            modern.Keep(indices.Handle, true);
            Call(Handle, Sel("drawIndexedPrimitives:indexCount:indexType:indexBuffer:indexBufferLength:instanceCount:"),
                (nint)type, (nint)count, (nint)format, indices.Address + (nint)offset, (nint)(indices.Length - offset), (nint)instances);
        }
        else Call(Handle, Sel("drawIndexedPrimitives:indexCount:indexType:indexBuffer:indexBufferOffset:instanceCount:"),
            (nint)type, (nint)count, (nint)format, indices.Handle, (nint)offset, (nint)instances);
    }
}

internal sealed class MetalComputeCommandEncoder(nint obj, Metal4Submission? modern) : MetalEncoder(obj, modern != null)
{
    private readonly nint table = modern?.BindTable(obj, 0) ?? 0;

    internal void SetComputePipelineState(MetalComputePipelineState state)
    {
        modern?.Keep(state.Handle);
        Set("setComputePipelineState:", state.Handle);
    }

    internal void SetBuffer(MetalBuffer buffer, nuint offset, nuint index)
    {
        if (modern != null) modern.Bind(table, buffer, offset, index);
        else Send(Handle, Sel("setBuffer:offset:atIndex:"), buffer.Handle, (nint)offset, (nint)index);
    }

    internal void SetTexture(MetalNativeTexture texture, nuint index)
    {
        if (modern != null) modern.Bind(table, texture, index);
        else Send(Handle, Sel("setTexture:atIndex:"), texture.Handle, (nint)index);
    }

    internal void DispatchThreadgroups(MTLSize grid, MTLSize threads) =>
        Dispatch(Handle, Sel("dispatchThreadgroups:threadsPerThreadgroup:"), grid, threads);
}

internal sealed class MetalBlitCommandEncoder(nint obj, Metal4Submission? modern) : MetalEncoder(obj, modern != null)
{
    private void Track(MetalObject src, MetalObject dst)
    {
        modern?.Keep(src.Handle, true);
        modern?.Keep(dst.Handle, true);
    }

    internal void CopyFromBuffer(MetalBuffer src, nuint offset, MetalBuffer dst, nuint start, nuint length)
    {
        Track(src, dst);
        CopyBuffer(Handle, Sel("copyFromBuffer:sourceOffset:toBuffer:destinationOffset:size:"), src.Handle, offset, dst.Handle, start, length);
    }

    internal void CopyFromBuffer(MetalBuffer src, nuint offset, nuint pitch, nuint bytes, MTLSize size,
        MetalNativeTexture dst, nuint slice, nuint level, MTLOrigin origin)
    {
        Track(src, dst);
        CopyToTexture(Handle, Sel("copyFromBuffer:sourceOffset:sourceBytesPerRow:sourceBytesPerImage:sourceSize:toTexture:destinationSlice:destinationLevel:destinationOrigin:"),
            src.Handle, offset, pitch, bytes, size, dst.Handle, slice, level, origin);
    }

    internal void CopyFromTexture(MetalNativeTexture src, nuint slice, nuint level, MTLOrigin origin, MTLSize size,
        MetalBuffer dst, nuint offset, nuint pitch, nuint bytes)
    {
        Track(src, dst);
        CopyToBuffer(Handle, Sel("copyFromTexture:sourceSlice:sourceLevel:sourceOrigin:sourceSize:toBuffer:destinationOffset:destinationBytesPerRow:destinationBytesPerImage:"),
            src.Handle, slice, level, origin, size, dst.Handle, offset, pitch, bytes);
    }
}
