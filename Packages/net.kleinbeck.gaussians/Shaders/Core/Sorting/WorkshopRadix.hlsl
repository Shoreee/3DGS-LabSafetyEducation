// Stable Shader Model 5 radix sorting for a Windows player built on macOS.
// Keep the original 3840-key partition, indirect counts and ping-pong layout.
uint e_numKeys, e_radixShift, e_threadBlocks;
#if defined(GAUSSIANS_GPU_SORT_COUNT)
ByteAddressBuffer b_sortCounts;
#define e_numKeys b_sortCounts.Load(0)
#define e_threadBlocks b_sortCounts.Load(4)
#endif
StructuredBuffer<uint> b_sort, b_sortPayload;
RWStructuredBuffer<uint> b_alt, b_altPayload, b_passHist, b_globalHist;
groupshared uint bins[256];
groupshared uint laneBits[2048];
uint Digit(uint key) { return (key >> e_radixShift) & 255; }

[numthreads(GROUP_SIZE,1,1)]
void InitDeviceRadixSort(uint3 id:SV_DispatchThreadID) { b_globalHist[id.x]=0; }

// Exclusive prefix of the 256 shared histogram entries.
uint BinPrefix(uint lane,uint value)
{
    bins[lane]=value;
    GroupMemoryBarrierWithGroupSync();
    [unroll] for(uint step=1;step<256;step*=2)
    {
        uint addend=lane>=step ? bins[lane-step] : 0;
        GroupMemoryBarrierWithGroupSync();
        bins[lane]+=addend;
        GroupMemoryBarrierWithGroupSync();
    }
    return bins[lane]-value;
}

[numthreads(256,1,1)]
void Upsweep(uint lane:SV_GroupIndex,uint3 group:SV_GroupID)
{
    if (e_numKeys==0) return;
    bins[lane]=0;
    GroupMemoryBarrierWithGroupSync();
    uint first=group.x*3840;
    for(uint i=first+lane;i<min(e_numKeys,first+3840);i+=256)
        InterlockedAdd(bins[Digit(b_sort[i])],1);
    GroupMemoryBarrierWithGroupSync();
    uint value=bins[lane];
    b_passHist[lane*e_threadBlocks+group.x]=value;
    GroupMemoryBarrierWithGroupSync();
    uint prefix=BinPrefix(lane,value);
    InterlockedAdd(b_globalHist[(e_radixShift>>3)*256+lane],prefix);
}

[numthreads(256,1,1)]
void Scan(uint lane:SV_GroupIndex,uint3 group:SV_GroupID)
{
    uint carry=0;
    for(uint start=0;start<e_threadBlocks;start+=256)
    {
        uint partition=start+lane, index=group.x*e_threadBlocks+partition;
        uint n=partition<e_threadBlocks ? b_passHist[index] : 0;
        uint prefix=BinPrefix(lane,n);
        if(partition<e_threadBlocks) b_passHist[index]=carry+prefix;
        carry+=bins[255];
        GroupMemoryBarrierWithGroupSync();
    }
}

[numthreads(256,1,1)]
void Downsweep(uint lane:SV_GroupIndex,uint3 group:SV_GroupID)
{
    if (e_numKeys==0) return;
    bins[lane]=b_passHist[lane*e_threadBlocks+group.x]+b_globalHist[(e_radixShift>>3)*256+lane];
    uint first=group.x*3840;
    uint limit=min(e_numKeys,first+3840);
    for(uint start=first;start<limit;start+=256)
    {
        [unroll] for(uint j=0;j<8;j++) laneBits[lane*8+j]=0;
        GroupMemoryBarrierWithGroupSync();
        uint i=start+lane, key=0, digit=0;
        if(i<limit)
        {
            key=b_sort[i]; digit=Digit(key);
            InterlockedOr(laneBits[digit*8+(lane>>5)],1u<<(lane&31));
        }
        GroupMemoryBarrierWithGroupSync();
        if(i<limit)
        {
            uint rank=0;
            [unroll] for(uint word=0;word<8;word++)
            {
                uint mask=word<(lane>>5) ? 0xffffffffu : word==(lane>>5) ? (1u<<(lane&31))-1u : 0;
                rank+=countbits(laneBits[digit*8+word] & mask);
            }
            uint dest=bins[digit]+rank;
            b_alt[dest]=key; b_altPayload[dest]=b_sortPayload[i];
        }
        uint stripeCount=0;
        [unroll] for(uint k=0;k<8;k++) stripeCount+=countbits(laneBits[lane*8+k]);
        GroupMemoryBarrierWithGroupSync();
        bins[lane]+=stripeCount;
        GroupMemoryBarrierWithGroupSync();
    }
}
