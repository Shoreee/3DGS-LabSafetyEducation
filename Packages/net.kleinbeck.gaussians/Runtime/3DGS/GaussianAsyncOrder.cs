// SPDX-License-Identifier: MIT
// Follows PICOSplat's CPUAsynchronous architecture: a worker computes a complete
// order while rendering retains the previous completed order. Unlike quantized
// depth buckets, all 32 FP32 sortable depth bits are retained here.
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gaussians.ThreeD {
    internal sealed class GaussianAsyncOrder : IDisposable {
        readonly Vector3[] positions;
        readonly uint[] keys, ids, scratchKeys, scratchIds;
        readonly uint[] uploadIds;
        readonly int[] histogram=new int[4 * 256];
        readonly CancellationTokenSource cancellation=new();
        Task<(double Milliseconds, uint[] Ids)> job;
        Vector3 lastDepthAxis;
        bool lastBackToFront;
        bool hasView;
        public readonly GraphicsBuffer Order;
        public bool Ready {get;private set;}
        public double LastSortMs {get;private set;}
        public GaussianAsyncOrder(Vector3[] worldPositions){
            positions=worldPositions;int n=positions.Length;
            keys=new uint[n];ids=new uint[n];scratchKeys=new uint[n];scratchIds=new uint[n];uploadIds=new uint[n];
            for(int i=0;i<n;i++)ids[i]=(uint)i;
            Order=new GraphicsBuffer(GraphicsBuffer.Target.Structured,n,4){name="Original Gaussian asynchronous CPU order"};Order.SetData(ids);
        }
        public bool Update(CommandBuffer cmd, Matrix4x4 view,bool backToFront){
            bool published=false;
            if(job!=null && job.IsCompleted){
                if(job.IsFaulted)throw new InvalidOperationException("Gaussian CPU sort failed",job.Exception);
                if (!job.IsCanceled)
                {
                    var result = job.Result;
                    LastSortMs = result.Milliseconds;
                    Array.Copy(result.Ids, uploadIds, uploadIds.Length);
                    cmd.SetBufferData(Order, uploadIds);
                    Ready = true;
                    published = true;
                }
                job=null;
            }
            // Translation adds the same constant to every depth and cannot change its order.
            var depthAxis = new Vector3(view.m20, view.m21, view.m22);
            if (job == null && (!hasView || !depthAxis.Equals(lastDepthAxis) || backToFront != lastBackToFront)) {
                lastDepthAxis = depthAxis;
                lastBackToFront = backToFront;
                hasView = true;
                job = Task.Run(() => Sort(depthAxis, backToFront, cancellation.Token), cancellation.Token);
            }
            return published;
        }
        static uint DepthKey(float value){
            uint bits=unchecked((uint)BitConverter.SingleToInt32Bits(value));
            return bits ^ ((bits&0x80000000u)!=0?0xffffffffu:0x80000000u);
        }
        (double Milliseconds, uint[] Ids) Sort(Vector3 depthAxis, bool backToFront, CancellationToken token){
            var watch = Stopwatch.StartNew();
            int count = positions.Length;
            Array.Clear(histogram, 0, histogram.Length);
            // Digit totals do not depend on permutation. Build all four while
            // writing the original depth keys, removing four full key scans.
            for (int i = 0; i < count; i++)
            {
                if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
                var p = positions[i];
                uint key = DepthKey(depthAxis.x*p.x + depthAxis.y*p.y + depthAxis.z*p.z);
                if (!backToFront) key = ~key;
                keys[i] = key;
                ids[i] = (uint)i;
                ++histogram[key & 255];
                ++histogram[256 + ((key >> 8) & 255)];
                ++histogram[512 + ((key >> 16) & 255)];
                ++histogram[768 + (key >> 24)];
            }

            uint[] inputKeys = keys, outputKeys = scratchKeys;
            uint[] inputIds = ids, outputIds = scratchIds;
            for (int digit = 0; digit < 4; digit++)
            {
                token.ThrowIfCancellationRequested();
                int offset = digit * 256;
                int shift = digit * 8;
                bool singleBin = histogram[offset + (int)((inputKeys[0] >> shift) & 255)] == count;
                if (singleBin) continue;
                int prefix = 0;
                for (int bin = offset; bin < offset + 256; bin++)
                {
                    int population = histogram[bin];
                    histogram[bin] = prefix;
                    prefix += population;
                }
                for (int i = 0; i < count; i++)
                {
                    uint key = inputKeys[i];
                    int bin = offset + (int)((key >> shift) & 255);
                    int destination = histogram[bin]++;
                    outputKeys[destination] = key;
                    outputIds[destination] = inputIds[i];
                }
                (inputKeys, outputKeys) = (outputKeys, inputKeys);
                (inputIds, outputIds) = (outputIds, inputIds);
            }
            return (watch.Elapsed.TotalMilliseconds, inputIds);
        }

        public void Dispose(){cancellation.Cancel();Order?.Dispose();}
    }
}
