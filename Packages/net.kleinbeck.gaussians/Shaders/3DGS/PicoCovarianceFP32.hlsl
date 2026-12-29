/*
 * Adapted from PICOSplat compute_transform.cs.hlsl.
 * Copyright (c) 2025 PICO Technology Co., Ltd.
 * MIT license: ../../ThirdParty/PICOSplat/LICENSE.md
 *
 * Unity adaptation: FP32 source covariance, column-vector matrices, asymmetric
 * per-eye projections, and the existing 0.3 pixel reconstruction filter.
 * The original reference is retained in ThirdParty/PICOSplat.
 */
void SplatScreenJacobian(float4 clip, float4x4 localToClip, float2 screen,
    out float3 jw0, out float3 jw1)
{
    // J*W is the quotient-rule derivative of clip.xy / clip.w. Reuse the
    // projected center and the CPU-precomposed local-to-clip matrix.
    float invW = rcp(clip.w);
    float2 ndc = clamp(clip.xy * invW, -1.3, 1.3);
    float2 pixelsPerClipUnit = (screen * 0.5) * invW;
    float3 w = localToClip[3].xyz;
    jw0 = (localToClip[0].xyz - ndc.x * w) * pixelsPerClipUnit.x;
    jw1 = (localToClip[1].xyz - ndc.y * w) * pixelsPerClipUnit.y;
}

float3 PicoProjectedCovarianceFP32(float4 clip, float3 covariance0, float3 covariance1,
    float4x4 localToClip, float2 screen)
{
    float3 jw0, jw1;
    SplatScreenJacobian(clip, localToClip, screen, jw0, jw1);
    // Direct J*W*Sigma row products for the symmetric 2x2 projection.
    float3 sigmaRow0=covariance0;
    float3 sigmaRow1=float3(covariance0.y,covariance1.xy);
    float3 sigmaRow2=float3(covariance0.z,covariance1.yz);
    float3 jwSigma0=jw0.x*sigmaRow0+jw0.y*sigmaRow1+jw0.z*sigmaRow2;
    float3 jwSigma1=jw1.x*sigmaRow0+jw1.y*sigmaRow1+jw1.z*sigmaRow2;
    return float3(dot(jwSigma0,jw0)+.3,dot(jwSigma0,jw1),dot(jwSigma1,jw1)+.3);
}
