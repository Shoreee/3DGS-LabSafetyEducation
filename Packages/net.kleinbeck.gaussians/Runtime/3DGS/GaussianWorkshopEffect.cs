// Source positions, opacity and SH coefficients stay immutable throughout the round.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gaussians.ThreeD
{
    public static class GaussianWorkshopEffect
    {
        struct Region
        {
            public Vector4 centerAndTime, inverseRadii;
        }

        static readonly List<Region> found = new();
        static Vector4 scan;
        static float clock;
        static int round;

        // Only the expanding room transition affects projected positions and visibility.
        // Success glints animate in the draw shader and never invalidate the view cache.
        public static int Revision { get; private set; }

        public static void SetScan(Vector4 value)
        {
            if (scan.Equals(value)) return;
            scan = value;
            ++Revision;
        }

        public static void AddFound(Vector3 center, Vector3 radii, float now)
        {
            if (Mathf.Min(radii.x, radii.y, radii.z) <= 0f) return;
            clock = now;
            found.Add(new Region
            {
                centerAndTime = new Vector4(center.x, center.y, center.z, now),
                inverseRadii = new Vector4(1f / radii.x, 1f / radii.y, 1f / radii.z, 0)
            });
        }

        public static void Tick(float now) => clock = now;

        public static void Clear()
        {
            SetScan(default);
            found.Clear();
            ++round;
        }

        internal static void Bind(CommandBuffer cmd, ComputeShader shader)
            => cmd.SetComputeVectorParam(shader, "_WorkshopScan", scan);

        // Group indices are stable across both eyes and all sort orders, but a camera
        // can have a different set/order of participating banks. Cache per group layout.
        internal sealed class FlowMap : IDisposable
        {
            GraphicsBuffer data;
            int applied, generation;
            bool active;
            internal long Bytes => (long)(data?.count ?? 0) * sizeof(uint);

            internal void Invalidate() => applied = 0;

            internal void Bind(GaussiansGroup.CameraResources group)
            {
                active = found.Count > 0 &&
                    !(group.Camera.TryGetComponent<GaussianSplat3DBuiltinSettings>(out var settings) && settings.m_HideWorkshopFlow);
                if (generation != round)
                {
                    generation = round;
                    Invalidate();
                }
                if (active && data == null)
                {
                    data = new GraphicsBuffer(GraphicsBuffer.Target.Structured, checked(group.Capacity * 2), sizeof(uint))
                        { name = "Workshop local flow" };
                }
                // Keep the structured-buffer slot valid even on a clean photo camera.
                group.Properties.SetBuffer("_WorkshopFlow", data ?? group.Buffers.GpuSortKeys);
                group.Properties.SetFloat("_WorkshopTime", active ? clock : -1f);
            }

            internal void Prepare(GaussiansGroup.CameraResources group, CommandBuffer cmd)
            {
                if (!active || applied >= found.Count) return;
                var shader = group.Shader;
                int kernel = shader.FindKernel("CSWorkshopMark");
                cmd.SetComputeBufferParam(shader, kernel, "_WorkshopFlowOut", data);
                // Only visit new regions. The first one also initializes non-members to zero.
                for (; applied < found.Count; ++applied)
                {
                    var region = found[applied];
                    cmd.SetComputeVectorParam(shader, "_WorkshopMark", region.centerAndTime);
                    cmd.SetComputeVectorParam(shader, "_WorkshopInverseRadii", region.inverseRadii);
                    cmd.SetComputeIntParam(shader, "_WorkshopFirstMark", applied == 0 ? 1 : 0);
                    for (int i = 0; i < group.Members.Count; ++i)
                        group.Members[i].MarkWorkshopRegion(cmd, kernel, group.Views[i].ViewBase);
                }
            }

            public void Dispose()
            {
                data?.Dispose();
                data = null;
                Invalidate();
            }
        }
    }
}
