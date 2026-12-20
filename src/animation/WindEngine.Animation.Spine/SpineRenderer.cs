#nullable enable annotations
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
/******************************************************************************
 * Spine Runtimes License Agreement
 * Last updated April 5, 2025. Replaces all prior versions.
 *
 * Copyright (c) 2013-2026, Esoteric Software LLC
 *
 * Integration of the Spine Runtimes into software or otherwise creating
 * derivative works of the Spine Runtimes is permitted under the terms and
 * conditions of Section 2 of the Spine Editor License Agreement:
 * http://esotericsoftware.com/spine-editor-license
 *
 * Otherwise, it is permitted to integrate the Spine Runtimes into software or
 * otherwise create derivative works of the Spine Runtimes (collectively,
 * "Products"), provided that each user of the Products must obtain their own
 * Spine Editor license and redistribution of the Products in any form must
 * include this license and copyright notice.
 *
 * THE SPINE RUNTIMES ARE PROVIDED BY ESOTERIC SOFTWARE LLC "AS IS" AND ANY
 * EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
 * WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
 * DISCLAIMED. IN NO EVENT SHALL ESOTERIC SOFTWARE LLC BE LIABLE FOR ANY DIRECT,
 * INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES.
 *****************************************************************************/
using global::Spine;
using System;
using System.Collections.Generic;
using System.IO;
using WindEngine.Resources;

namespace WindEngine.Animation.Spine
{
    public sealed class SpineRenderer : IDisposable
    {
        private static readonly int[] QuadTriangles = [0, 1, 2, 2, 3, 0];
        private readonly SkeletonClipping clipper = new();
        private readonly HashSet<string> issuedWarnings = new(StringComparer.Ordinal);
        private TriangleVertices[] triangles = new TriangleVertices[16];
        private float[] worldVertices = new float[8];
        private readonly RenderContext render;
        private readonly ResourceLease<RenderEffectDefinition> shaderLease;
        private readonly RenderEffect twoColorEffect;
        private readonly RenderEffectAutoState twoColorState = new();
        private Color? activeDarkColor;
        private bool disposed;
        public SpineRenderer(RenderContext render, ResourceManager resources)
        {
            this.render = render ?? throw new ArgumentNullException(nameof(render));
            shaderLease = new SpineResources(resources).TwoColor.Load();
            try
            {
                twoColorEffect = render.GraphicsDriver.RenderDevice.GetEffect(shaderLease.Value);
            }
            catch
            {
                shaderLease.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            try { twoColorState.Dispose(); }
            finally { shaderLease.Dispose(); }
        }

        public UnsupportedSpineFeatureBehavior UnsupportedFeatureBehavior { get; set; } = UnsupportedSpineFeatureBehavior.WarnAndSkip;
        public Action<string>? WarningSink { get; set; } = message => System.Diagnostics.Trace.TraceWarning(message);

        public void Draw(DrawingContext graphics, Skeleton skeleton)
        {
            PortableLibraryCompat.ThrowIfDisposed(disposed, this);
            if (graphics != null && !ReferenceEquals(graphics.Context, render))
            {
                throw new InvalidOperationException("Spine renderer belongs to another render context.");
            }

            if (graphics == null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            if (skeleton == null)
            {
                throw new ArgumentNullException(nameof(skeleton));
            }

            ExposedList<Slot> drawOrder = skeleton.DrawOrder.AppliedPose;
            Slot[] drawOrderItems = drawOrder.Items;
            Color32F skeletonColor = skeleton.GetColor();
            try
            {
                for (int i = 0; i < drawOrder.Count; i++)
                {
                    Slot slot = drawOrderItems[i];
                    SlotPose slotPose = slot.AppliedPose;
                    if (!slot.Bone.Active)
                    {
                        clipper.ClipEnd(slot);
                        continue;
                    }

                    Attachment attachment = slotPose.Attachment;
                    if (attachment is ClippingAttachment clippingAttachment)
                    {
                        clipper.ClipStart(skeleton, slot, clippingAttachment);
                        continue;
                    }

                    if (!TryResolveBlendMode(slot, out DrawMode drawMode))
                    {
                        clipper.ClipEnd(slot);
                        continue;
                    }

                    if (!TryGetGeometry(skeleton, slot, slotPose, attachment, out Image texture, out Color32F attachmentColor, out float[] vertices, out int verticesCount, out int[] indices, out int indicesCount, out float[] uvs))
                    {
                        clipper.ClipEnd(slot);
                        continue;
                    }

                    Color32F combinedColor = skeletonColor * slotPose.GetColor() * attachmentColor;
                    uint packedColor = PackColor(combinedColor);
                    if ((packedColor >> 24) == 0)
                    {
                        clipper.ClipEnd(slot);
                        continue;
                    }

                    if (clipper.IsClipping)
                    {
                        clipper.ClipTriangles(vertices, indices, indicesCount, uvs);
                        vertices = clipper.ClippedVertices.Items;
                        verticesCount = clipper.ClippedVertices.Count >> 1;
                        indices = clipper.ClippedTriangles.Items;
                        indicesCount = clipper.ClippedTriangles.Count;
                        uvs = clipper.ClippedUVs.Items;
                    }

                    if (verticesCount > 0 && indicesCount >= 3)
                    {
                        Color32F? slotDarkColor = slotPose.GetDarkColor();
                        Color? darkColor = slotDarkColor.HasValue ? PackDarkColor(slotDarkColor.Value, combinedColor.a) : null;
                        DrawGeometry(graphics, texture, drawMode, packedColor, darkColor, vertices, verticesCount, indices, indicesCount, uvs);
                    }

                    clipper.ClipEnd(slot);
                }
            }
            finally
            {
                clipper.ClipEnd();
                EndTwoColor();
            }
        }

        private bool TryGetGeometry(Skeleton skeleton, Slot slot, SlotPose slotPose, Attachment attachment, out Image texture, out Color32F attachmentColor, out float[] vertices, out int verticesCount, out int[] indices, out int indicesCount, out float[] uvs)
        {
            texture = null;
            attachmentColor = default;
            vertices = worldVertices;
            verticesCount = 0;
            indices = null;
            indicesCount = 0;
            uvs = null;
            AtlasRegion atlasRegion;
            if (attachment is RegionAttachment regionAttachment)
            {
                attachmentColor = regionAttachment.GetColor();
                Sequence sequence = regionAttachment.Sequence;
                int sequenceIndex = sequence.ResolveIndex(slotPose);
                regionAttachment.ComputeWorldVertices(slot, sequence.GetOffsets(sequenceIndex), vertices, 0, 2);
                verticesCount = 4;
                indices = QuadTriangles;
                indicesCount = QuadTriangles.Length;
                uvs = sequence.GetUVs(sequenceIndex);
                atlasRegion = (AtlasRegion)sequence.GetRegion(sequenceIndex);
            }
            else if (attachment is MeshAttachment meshAttachment)
            {
                attachmentColor = meshAttachment.GetColor();
                int worldVerticesLength = meshAttachment.WorldVerticesLength;
                if (vertices.Length < worldVerticesLength)
                {
                    worldVertices = vertices = new float[worldVerticesLength];
                }

                meshAttachment.ComputeWorldVertices(skeleton, slot, vertices);
                verticesCount = worldVerticesLength >> 1;
                indices = meshAttachment.Triangles;
                indicesCount = indices.Length;
                Sequence sequence = meshAttachment.Sequence;
                int sequenceIndex = sequence.ResolveIndex(slotPose);
                uvs = sequence.GetUVs(sequenceIndex);
                atlasRegion = (AtlasRegion)sequence.GetRegion(sequenceIndex);
            }
            else
            {
                return false;
            }

            texture = atlasRegion.page.rendererObject as Image;
            if (texture == null)
            {
                throw new InvalidDataException($"Spine atlas page '{atlasRegion.page.name}' is not backed by a WindEngine image.");
            }

            return true;
        }

        private void DrawGeometry(DrawingContext graphics, Image texture, DrawMode drawMode, uint packedColor, Color? darkColor, float[] vertices, int verticesCount, int[] indices, int indicesCount, float[] uvs)
        {
            int triangleCount = indicesCount / 3;
            if (triangles.Length < triangleCount)
            {
                Array.Resize(ref triangles, Math.Max(triangleCount, triangles.Length * 2));
            }

            for (int triangleIndex = 0; triangleIndex < triangleCount; triangleIndex++)
            {
                int firstIndex = triangleIndex * 3;
                for (int corner = 0; corner < 3; corner++)
                {
                    int vertexIndex = indices[firstIndex + corner];
                    if ((uint)vertexIndex >= (uint)verticesCount)
                    {
                        throw new InvalidDataException("Spine mesh contains an out-of-range triangle index.");
                    }

                    int valueIndex = vertexIndex * 2;
                    triangles[triangleIndex][corner] = new TriVertex(vertices[valueIndex], vertices[valueIndex + 1], uvs[valueIndex], uvs[valueIndex + 1], packedColor);
                }
            }

            // Keep consecutive single-pass slots in draw order. Texture and blend changes
            // are handled by the batcher, and a changed tint updates the active pass.
            if (darkColor != activeDarkColor)
            {
                if (darkColor.HasValue)
                {
                    twoColorEffect.SetColor("DarkColor", darkColor.Value);
                    if (!activeDarkColor.HasValue) twoColorState.Reset(graphics, twoColorEffect);
                    activeDarkColor = darkColor;
                    if (twoColorState.IsDone)
                        throw new NotSupportedException("No Spine two-color shader was registered for this graphics backend.");
                }
                else
                {
                    EndTwoColor();
                }
            }

            // A multi-pass technique must finish all passes for this slot before the next slot.
            do
            {
                graphics.DrawTrianglesTex(texture, triangles.AsSpan(0, triangleCount), triangleCount, Color.White, (int)drawMode, graphics.TransX, graphics.TransY, graphics.LinearBlend, null);
            }
            while (twoColorState.PassCount > 1 && twoColorState.NextPass());
            if (twoColorState.PassCount > 1) EndTwoColor();
        }

        private void EndTwoColor()
        {
            if (!activeDarkColor.HasValue) return;
            activeDarkColor = null;
            twoColorState.Reset();
        }

        private bool TryResolveBlendMode(Slot slot, out DrawMode drawMode)
        {
            switch (slot.Data.BlendMode)
            {
                case BlendMode.Normal:
                    drawMode = DrawMode.Normal;
                    return true;
                case BlendMode.Additive:
                    drawMode = DrawMode.Additive;
                    return true;
                case BlendMode.Multiply:
                    drawMode = DrawMode.Multiply;
                    return true;
                case BlendMode.Screen:
                    drawMode = DrawMode.Screen;
                    return true;
                default:
                    // A user warning callback can draw with the same context.
                    EndTwoColor();
                    drawMode = DrawMode.Normal;
                    return HandleUnsupportedFeature($"blend:{slot.Data.BlendMode}", $"Spine slot '{slot.Data.Name}' uses an unknown blend mode and was skipped.");
            }
        }

        private bool HandleUnsupportedFeature(string key, string message)
        {
            if (UnsupportedFeatureBehavior == UnsupportedSpineFeatureBehavior.Throw)
            {
                throw new NotSupportedException(message);
            }

            if (issuedWarnings.Add(key))
            {
                WarningSink?.Invoke(message);
            }

            return false;
        }

        private static uint PackColor(Color32F color)
        {
            uint alpha = ToByte(color.a);
            uint red = ToByte(color.r);
            uint green = ToByte(color.g);
            uint blue = ToByte(color.b);
            return (alpha << 24) | (red << 16) | (green << 8) | blue;
        }

        private static Color PackDarkColor(Color32F color, float alpha)
        {
            return new Color((int)ToByte(color.r), (int)ToByte(color.g), (int)ToByte(color.b), (int)ToByte(alpha));
        }

        private static uint ToByte(float value)
        {
            return (uint)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
        }
    }
}
