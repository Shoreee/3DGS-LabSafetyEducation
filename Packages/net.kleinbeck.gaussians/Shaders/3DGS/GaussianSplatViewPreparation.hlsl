// SPDX-License-Identifier: MIT
// View-only kernels; source formats and sorting remain unchanged.
uint _ViewDataBase, _ViewDataStride;
struct SplatEyeParameters
{
    float4x4 matrixMV, matrixMVP, projection;
    float4 screen, localCamera;
};
float4x4 _StereoRightMatrixMV, _StereoRightMatrixMVP, _StereoRightProjection;
float4 _StereoRightScreen, _StereoRightCamera, _SplatLocalCamera;

SplatEyeParameters GetSplatEye(uint eyeIndex)
{
    SplatEyeParameters eye;
    if (eyeIndex == 0)
    {
        eye.matrixMV = _MatrixMV; eye.matrixMVP = _MatrixMVP;
        eye.projection = _ProjectionMatrix; eye.screen = _VecScreenParams;
        eye.localCamera = _SplatLocalCamera;
    }
    else
    {
        eye.matrixMV = _StereoRightMatrixMV; eye.matrixMVP = _StereoRightMatrixMVP;
        eye.projection = _StereoRightProjection; eye.screen = _StereoRightScreen;
        eye.localCamera = _StereoRightCamera;
    }
    return eye;
}

// Fail open for uncertain projections. Bounds are in pixels around the clip center.
// One pixel of guard also covers edge rasterization and small arithmetic differences.
bool OutsideSplatViewport(float4 clip, float2 extent, SplatEyeParameters eye)
{
    if (clip.w <= 1.0e-6 || !all(isfinite(clip)) || !all(isfinite(extent))) return false;
    float2 distance = (abs(clip.xy / clip.w) - 1.0) * eye.screen.xy * 0.5;
    return any(distance > extent * 1.001 + 1.0);
}

// Standard splats move only XY; the center supplies clip-space depth at
// every vertex. A small guard leaves borderline cases to hardware clipping.
float4 SplatFarPlane(float4x4 matrixMVP)
{
#if defined(UNITY_REVERSED_Z)
    return matrixMVP[2];
#else
    return matrixMVP[3] - matrixMVP[2];
#endif
}

bool OutsideSplatFarPlane(float4 clip)
{
#if defined(UNITY_REVERSED_Z)
    float inside = clip.z;
#else
    float inside = clip.w - clip.z;
#endif
    return inside < -1.0e-5 * max(1.0, abs(clip.w));
}

bool EarlyOutsideSplatViewport(float3x3 rotScale, float4 centerClip, SplatEyeParameters eye)
{
    // In-view centers cannot be rejected; avoid extra matrix work for these.
    if (centerClip.w <= 1.0e-6 || all(abs(centerClip.xy) <= centerClip.w)) return false;
    // Use the same clamped pixel Jacobian as the full covariance projection.
    if (!all(isfinite(centerClip))) return false;
    float3 jx, jy;
    SplatScreenJacobian(centerClip, eye.matrixMVP, eye.screen.xy, jx, jy);
    float3 rx = mul(jx, rotScale) * _SplatScale;
    float3 ry = mul(jy, rotScale) * _SplatScale;
    float2 diagonal = float2(dot(rx, rx), dot(ry, ry)) + 0.3;
    // For axes sqrt(2*lambda)*eigenvector and half-extent 2, Cauchy-Schwarz
    // gives quad AABB <= 4*sqrt(diagonal). Do not assume a 3-sigma ellipse:
    // the rasterized square extends beyond it. Inflate for cancellation in the
    // full covariance path; axis clamping can only make its footprint smaller.
    float errorGuard = (diagonal.x + diagonal.y) * 1.0e-4;
    return OutsideSplatViewport(centerClip, 4.0 * sqrt(diagonal + errorGuard), eye);
}

#include "GaussianSplatOptimalProjection.hlsl"

// The PICO reference renderer also precomputes static covariance instead of
// rebuilding quaternion/scale matrices for each eye on every rendered frame.
SplatData LoadViewSplat(uint idx)
{
    if (_UseStaticCovariance == 0) return LoadSplatData(idx, _DeferredSHLoading == 0);
    if (_SplatFloatSource != 0) {
        GaussianFloatAttributes attributes=_SplatFloatAttributes[idx];
        SplatData original=(SplatData)0;
        original.pos=attributes.positionOpacity.xyz;original.opacity=attributes.positionOpacity.w;
        original.rot=float4(0,0,0,1);original.scale=1;
        if (_DeferredSHLoading == 0) original.sh=LoadSplatSH(idx,0);
        return original;
    }
    SplatData value=(SplatData)0;
    value.pos=LoadSplatPos(idx);
    half4 color=LoadSplatColTex(SplatIndexToPixelIndex(idx));
    value.opacity=color.a;value.sh.col=color.rgb;
    value.rot=float4(0,0,0,1);value.scale=1;
    if (_DeferredSHLoading == 0) value.sh=LoadSplatSH(idx,value.sh.col);
    return value;
}
void LoadViewCovariance(uint idx,float3x3 rotScale,out float3 c0,out float3 c1)
{
    if (_UseStaticCovariance != 0) {c0=_StaticCovariance[idx*2].xyz;c1=_StaticCovariance[idx*2+1].xyz;}
    else CalcCovariance3D(rotScale,c0,c1);
}

// A single shape in object space for multipass, shared stereo and mono views.
float4 _WorkshopScan;
float WorkshopGrain(float3 p)
{
    p = frac(p * float3(17.13, 29.71, 43.57));
    return frac(dot(p, p.yzx + 19.19) * 31.7);
}

bool WorkshopReveal(inout float3 position, inout half opacity, out float glow)
{
    glow = 0;
    if (_WorkshopScan.w <= 0) return true;
    float grain = WorkshopGrain(position);
    float edge = _WorkshopScan.w - distance(position, _WorkshopScan.xyz) - grain * .18;
    if (edge < -.18) return false;
    float veil = 1.0 - smoothstep(.02, .42, edge);
    float crest = 1.0 - smoothstep(.02, .15, abs(edge - .045));
    opacity *= smoothstep(-.18, .05, edge);
    position.z += veil * grain * .055;
    glow = (.35 * veil + .65 * crest) * (.5 + .5 * grain);
    return true;
}

void CalculateViewDataForEye(uint idx, SplatEyeParameters eye, uint outputOffset)
{
    if (idx >= _SplatCount)
        return;

    BENCHMARK_COUNT(0);
    SplatViewData view = (SplatViewData)0;
    // Rejected records overwrite the previous view; valid records are written once.
#define REJECT_SPLAT_VIEW(reason) { BENCHMARK_COUNT(reason); RejectSplatView(outputOffset + idx); return; }
    bool selected = false;
    if (_SplatBitsValid)
    {
        uint mask = 1u << (idx & 31u);
        if ((_SplatDeletedBits.Load((idx / 32u) * 4u) & mask) != 0u) REJECT_SPLAT_VIEW(1)
        selected = (_ViewSelectedBits.Load((idx / 32u) * 4u) & mask) != 0u;
    }
    // Float sources are already deformed by the source provider at this point.
    // Optional deferred SH allows an independent A/B comparison.
    SplatData splat = LoadViewSplat(idx);
    if (!all(isfinite(float4(splat.pos, splat.opacity))) ||
        !all(isfinite(splat.scale)) || !all(isfinite(splat.rot))) REJECT_SPLAT_VIEW(2)
    if (IsSplatCut(splat.pos)) REJECT_SPLAT_VIEW(3)
    float glow;
    if (!WorkshopReveal(splat.pos, splat.opacity, glow)) REJECT_SPLAT_VIEW(3)
    float depth = -mul(eye.matrixMV, float4(splat.pos, 1)).z;
    // CPU combines camera near plane and optional minimum center depth. The reason
    // expression compiles out outside diagnostics, leaving one depth comparison.
    if (depth <= _SplatCullDistance)
        REJECT_SPLAT_VIEW(depth <= max(_SplatNearClip, 1.0e-6) ? 4 : 6)
    half effectiveOpacity = min(splat.opacity * (half)_SplatOpacityScale, 65000);
    if (!selected && (effectiveOpacity <= 0 || effectiveOpacity < _MinimumSplatOpacity)) REJECT_SPLAT_VIEW(5)
    float3x3 splatRotScaleMat = _UseStaticCovariance != 0 ? (float3x3)0 : CalcMatrixFromRotationScale(splat.rot, splat.scale);

    float4 centerClipPos = mul(eye.matrixMVP, float4(splat.pos, 1));
    float splatScale = _SplatScale;

    view.pos = centerClipPos;
    if (centerClipPos.w > 0)
    {

        if (_UseStaticCovariance == 0 && !UsesOptimalPerspective(eye) && _EarlyFrustumCulling != 0u && EarlyOutsideSplatViewport(splatRotScaleMat, centerClipPos, eye))
            REJECT_SPLAT_VIEW(11)

        float3 cov3d0, cov3d1;
        LoadViewCovariance(idx, splatRotScaleMat, cov3d0, cov3d1);
        float splatScale2 = splatScale * splatScale;
        cov3d0 *= splatScale2;
        cov3d1 *= splatScale2;
        uint projectionReason = PrepareSplatProjection(splat.pos, cov3d0, cov3d1,
            selected ? (half)-1 : effectiveOpacity, eye, view);
        if (projectionReason != 0u) REJECT_SPLAT_VIEW(projectionReason)

        if (_DeferredSHLoading != 0) splat.sh = LoadSplatSH(idx, splat.sh.col);

        float3 objViewDir = normalize(eye.localCamera.xyz - splat.pos);

        half4 col;
        col.rgb = ShadeSH(splat.sh, objViewDir, _SHOrder, _SHOnly != 0);
        col.rgb = lerp(col.rgb, half3(1,1,1), glow);
        col.a = effectiveOpacity;
        view.color.x = (f32tof16(col.r) << 16) | f32tof16(col.g);
        view.color.y = (f32tof16(col.b) << 16) | f32tof16(col.a);
        BENCHMARK_COUNT(10);
    }
    else { BENCHMARK_COUNT(9); }
    
    WriteSplatView(outputOffset + idx, view);
#undef REJECT_SPLAT_VIEW
}

// No cross-eye synchronization: an invocation owns both output records.
// False can retain a nonpositive clip-W record, matching the reference kernel.
bool BeginStereoEye(float3 pos, float3x3 rotScale, SplatEyeParameters eye, out SplatViewData view)
{
    view = (SplatViewData)0;
    float depth = -mul(eye.matrixMV, float4(pos, 1)).z;
    if (depth <= _SplatCullDistance) return false;
    view.pos = mul(eye.matrixMVP, float4(pos, 1));
    if (view.pos.w <= 0) return false;
#if !defined(GAUSSIANS_OPTIMAL_PROJECTION)
    if (_EarlyFrustumCulling != 0u && OutsideSplatFarPlane(view.pos)) return false;
#endif
    if (_UseStaticCovariance == 0 && !UsesOptimalPerspective(eye) && _EarlyFrustumCulling != 0u && EarlyOutsideSplatViewport(rotScale, view.pos, eye))
    { view = (SplatViewData)0; return false; }
    return true;
}

bool FinishStereoEye(float3 pos, float3 cov3d0, float3 cov3d1, half opacity, SplatEyeParameters eye, inout SplatViewData view)
{
    if (PrepareSplatProjection(pos, cov3d0, cov3d1, opacity, eye, view) != 0u)
    { view = (SplatViewData)0; return false; }
    return true;
}

void ShadeStereoEye(SplatSHData sh, float3 objectPos, half opacity, float glow, SplatEyeParameters eye, inout SplatViewData view)
{
    float3 objViewDir = normalize(eye.localCamera.xyz - objectPos);
    half4 col;
    col.rgb = ShadeSH(sh, objViewDir, _SHOrder, _SHOnly != 0);
    col.rgb = lerp(col.rgb, half3(1,1,1), glow);
    col.a = opacity;
    view.color.x = (f32tof16(col.r) << 16) | f32tof16(col.g);
    view.color.y = (f32tof16(col.b) << 16) | f32tof16(col.a);
}

#if !defined(GAUSSIANS_OPTIMAL_PROJECTION)
StructuredBuffer<float4> _SpatialClusterBounds;
uint _UseSpatialClusters;
groupshared uint gs_ClusterOutsideStereo;

// Interval bounds for clip coordinates of all centers in a workgroup.
float ClusterMax(float4 plane, float3 center, float3 extent)
{
    return dot(plane, float4(center, 1.0)) + dot(abs(plane.xyz), extent);
}

bool ClusterOutsideEye(float3 center, float3 extent, float maxScale, SplatEyeParameters eye)
{
    float4 depth = -eye.matrixMV[2];
    float farthestDepth = ClusterMax(depth, center, extent);
    if (farthestDepth < _SplatCullDistance - 1.0e-3) return true;

    float4 w = eye.matrixMVP[3];
    float maxW = ClusterMax(w, center, extent);
    if (ClusterMax(SplatFarPlane(eye.matrixMVP), center, extent) <
        -1.0e-4 * (1.0 + abs(maxW) + length(center) + length(extent))) return true;
    // Skip side rejection if the centers straddle the camera plane, or this
    // cluster could exceed the finite range of the projection bound.
    if (ClusterMax(-w, center, extent) >= -1.0e-5 ||
        !isfinite(maxW) || !isfinite(maxScale) || any(eye.screen.xy <= 0)) return false;
    float4 x = eye.matrixMVP[0];
    float4 y = eye.matrixMVP[1];
    float2 separation = -float2(max(ClusterMax(w-x, center, extent), ClusterMax(w+x, center, extent)),
                               max(ClusterMax(w-y, center, extent), ClusterMax(w+y, center, extent)));
    // Bound the clamped screen Jacobian in clip space (before division by W),
    // using the largest principal scale in the cluster. Add the pixel filter,
    // the quad's full support and a numerical guard.
    float2 derivative = float2(length(x.xyz), length(y.xyz)) + 1.3 * length(w.xyz);
    float2 pixel = 2.0 * maxW / eye.screen.xy;
    float2 shape = derivative * (maxScale * abs(_SplatScale));
    float2 diagonal = shape * shape + 0.3 * pixel * pixel;
    float2 support = 4.01 * sqrt(diagonal + 1.0e-4 * (diagonal.x + diagonal.y));
    return any(separation > support + 2.0 * pixel + 1.0e-3 * (maxW + length(center) + length(extent)));
}
#endif

#if defined(GAUSSIANS_WRITE_STEREO_VISIBILITY)
RWStructuredBuffer<uint> _StereoVisibility;
#define WRITE_STEREO_VISIBILITY(value) _StereoVisibility[_ViewDataBase + idx] = value;
#define REJECT_STEREO { WRITE_STEREO_VISIBILITY(0u) return; }
#else
#define WRITE_STEREO_VISIBILITY(value)
#define REJECT_STEREO { RejectSplatView(_ViewDataBase + idx); RejectSplatView(_ViewDataBase + _ViewDataStride + idx); return; }
#endif

[numthreads(GROUP_SIZE,1,1)]
void CSCalcViewDataStereoShared(uint3 id : SV_DispatchThreadID, uint lane : SV_GroupIndex, uint3 group : SV_GroupID)
{
    uint idx = id.x;
    SplatEyeParameters left = GetSplatEye(0), right = GetSplatEye(1);
#if !defined(GAUSSIANS_OPTIMAL_PROJECTION)
    if (_UseSpatialClusters != 0)
    {
        if (lane == 0)
        {
            float4 minimum = _SpatialClusterBounds[group.x * 2];
            float3 maximum = _SpatialClusterBounds[group.x * 2 + 1].xyz;
            float3 center = (minimum.xyz + maximum) * 0.5;
            float3 extent = (maximum - minimum.xyz) * 0.5;
            if (_WorkshopScan.w > 0) extent.z += .055;
            gs_ClusterOutsideStereo = ClusterOutsideEye(center, extent, minimum.w, left) &&
                                      ClusterOutsideEye(center, extent, minimum.w, right);
        }
        GroupMemoryBarrierWithGroupSync();
    }
#endif
    if (idx >= _SplatCount) return;
#if !defined(GAUSSIANS_OPTIMAL_PROJECTION)
    if (_UseSpatialClusters != 0 && gs_ClusterOutsideStereo != 0) REJECT_STEREO
#endif
    bool selected = false;
    if (_SplatBitsValid)
    {
        uint mask = 1u << (idx & 31u);
        if ((_SplatDeletedBits.Load((idx / 32u) * 4u) & mask) != 0u) REJECT_STEREO
        selected = (_ViewSelectedBits.Load((idx / 32u) * 4u) & mask) != 0u;
    }
    SplatData splat = LoadViewSplat(idx);
    if (!all(isfinite(float4(splat.pos, splat.opacity))) ||
        !all(isfinite(splat.scale)) || !all(isfinite(splat.rot))) REJECT_STEREO
    if (IsSplatCut(splat.pos)) REJECT_STEREO
    float glow;
    if (!WorkshopReveal(splat.pos, splat.opacity, glow)) REJECT_STEREO
    half effectiveOpacity = min(splat.opacity * (half)_SplatOpacityScale, 65000);
    if (!selected && (effectiveOpacity <= 0 || effectiveOpacity < _MinimumSplatOpacity)) REJECT_STEREO

    float3x3 rotScale = _UseStaticCovariance != 0 ? (float3x3)0 : CalcMatrixFromRotationScale(splat.rot, splat.scale);
    SplatViewData leftView, rightView;
    bool shadeLeft = BeginStereoEye(splat.pos, rotScale, left, leftView);
    bool shadeRight = BeginStereoEye(splat.pos, rotScale, right, rightView);
    if (shadeLeft || shadeRight)
    {
        float3 cov3d0, cov3d1;
        LoadViewCovariance(idx, rotScale, cov3d0, cov3d1);
        float scale2 = _SplatScale * _SplatScale;
        cov3d0 *= scale2; cov3d1 *= scale2;
        if (shadeLeft) shadeLeft = FinishStereoEye(splat.pos, cov3d0, cov3d1, selected ? (half)-1 : effectiveOpacity, left, leftView);
        if (shadeRight) shadeRight = FinishStereoEye(splat.pos, cov3d0, cov3d1, selected ? (half)-1 : effectiveOpacity, right, rightView);
        if (shadeLeft || shadeRight)
        {
            if (_DeferredSHLoading != 0) splat.sh = LoadSplatSH(idx, splat.sh.col);
            if (shadeLeft) ShadeStereoEye(splat.sh, splat.pos, effectiveOpacity, glow, left, leftView);
            if (shadeRight) ShadeStereoEye(splat.sh, splat.pos, effectiveOpacity, glow, right, rightView);
        }
    }
    if (!shadeLeft && !shadeRight) REJECT_STEREO
    WRITE_STEREO_VISIBILITY(1u)
    if (shadeLeft) WriteSplatView(_ViewDataBase + idx, leftView);
    else RejectSplatView(_ViewDataBase + idx);
    if (shadeRight) WriteSplatView(_ViewDataBase + _ViewDataStride + idx, rightView);
    else RejectSplatView(_ViewDataBase + _ViewDataStride + idx);
#undef REJECT_STEREO
#undef WRITE_STEREO_VISIBILITY
}

[numthreads(GROUP_SIZE,1,1)]
void CSCalcViewData(uint3 id : SV_DispatchThreadID)
{ CalculateViewDataForEye(id.x, GetSplatEye(0), _ViewDataBase); }
[numthreads(GROUP_SIZE,1,1)]
void CSCalcViewDataDiagnostics(uint3 id : SV_DispatchThreadID)
{ CalculateViewDataForEye(id.x, GetSplatEye(0), _ViewDataBase); }
#undef BENCHMARK_COUNT
