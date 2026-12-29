// SPDX-License-Identifier: MIT
using System;
using UnityEngine;
using UnityEngine.XR;

namespace Gaussians.Core
{
    /// <summary>Immutable matrices and viewport sizes for one camera render pass.</summary>
    public readonly struct GaussianSplatCameraState
    {
        public readonly Matrix4x4 View, Projection, RightView, RightProjection;
        public readonly Vector2Int ScreenSize, RightScreenSize;
        public readonly int ViewCount, EyeIndex;
        public readonly int IndirectInstanceMultiplier;

        public GaussianSplatCameraState(Matrix4x4 view, Matrix4x4 projection,
            Matrix4x4 rightView, Matrix4x4 rightProjection, Vector2Int screenSize,
            Vector2Int rightScreenSize, int viewCount, int eyeIndex = 0, int indirectInstanceMultiplier = 1)
        {
            if (viewCount < 1 || viewCount > 2)
                throw new ArgumentOutOfRangeException(nameof(viewCount), "Gaussian splats support one or two views per pass.");
            View = view;
            Projection = projection;
            RightView = rightView;
            RightProjection = rightProjection;
            ScreenSize = screenSize;
            RightScreenSize = rightScreenSize;
            ViewCount = viewCount;
            EyeIndex = eyeIndex;
            IndirectInstanceMultiplier = viewCount > 1 ? Mathf.Clamp(indirectInstanceMultiplier, 1, viewCount) : 1;
        }

        // Preserve the existing shared center-eye sort/preparation matrices.
        // Per-eye 3D view projection continues to use View/RightView directly.
        internal void GetSharedMatrices(out Matrix4x4 view, out Matrix4x4 projection)
        {
            view = ViewCount > 1 ? AverageMatrices(View, RightView) : View;
            projection = ViewCount > 1 ? AverageMatrices(Projection, RightProjection) : Projection;
        }

        static Matrix4x4 AverageMatrices(Matrix4x4 a, Matrix4x4 b)
        {
            Matrix4x4 result = default;
            for (int row = 0; row < 4; ++row)
                for (int column = 0; column < 4; ++column)
                    result[row, column] = (a[row, column] + b[row, column]) * 0.5f;
            return result;
        }

        // Overrides exist only during a render callback. RenderGraph owns its own
        // value snapshot, so another camera or XR pass cannot overwrite its matrices.
        static Camera s_Camera;
        static GaussianSplatCameraState s_State;

        public Scope Apply(Camera camera) => new Scope(camera, this);

        public readonly struct Scope : IDisposable
        {
            readonly Camera m_PreviousCamera;
            readonly GaussianSplatCameraState m_PreviousState;
            internal Scope(Camera camera, GaussianSplatCameraState state)
            {
                m_PreviousCamera = s_Camera;
                m_PreviousState = s_State;
                s_Camera = camera;
                s_State = state;
            }
            public void Dispose()
            {
                s_Camera = m_PreviousCamera;
                s_State = m_PreviousState;
            }
        }

        static Vector2Int ViewportPixels(XRDisplaySubsystem.XRRenderPass pass, Rect normalizedViewport)
        {
            var target = pass.renderTargetDesc;
            return new Vector2Int(
                Mathf.Max(1, Mathf.RoundToInt(normalizedViewport.width * target.width)),
                Mathf.Max(1, Mathf.RoundToInt(normalizedViewport.height * target.height)));
        }

        public static GaussianSplatCameraState ForCamera(Camera camera)
        {
            if (ReferenceEquals(camera, s_Camera))
                return s_State;

            var activeEye = camera.stereoActiveEye;
            var display = GaussianRenderTargets.RunningXrDisplay();
            bool stereo = camera.stereoEnabled;
            int eyeIndex = activeEye == Camera.MonoOrStereoscopicEye.Right ? 1 : 0;
            var monoSize = new Vector2Int(camera.pixelWidth, camera.pixelHeight);
            if (stereo && display != null && display.GetRenderPassCount() >= 2 &&
                activeEye != Camera.MonoOrStereoscopicEye.Mono &&
                GaussianRenderTargets.TryGetXrPass(display, eyeIndex, out var eyePass))
            {
                eyePass.GetRenderParameter(camera, 0, out var eye);
                var size = ViewportPixels(eyePass, eye.viewport);
                return new GaussianSplatCameraState(eye.view, eye.projection, eye.view, eye.projection,
                    size, size, 1);
            }

            var view = stereo ? camera.GetStereoViewMatrix(Camera.StereoscopicEye.Left) : camera.worldToCameraMatrix;
            var projection = stereo ? camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left) : camera.projectionMatrix;
            var rightView = stereo ? camera.GetStereoViewMatrix(Camera.StereoscopicEye.Right) : view;
            var rightProjection = stereo ? camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right) : projection;
            bool hasXrPass = GaussianRenderTargets.TryGetXrPass(camera, out var pass);
            var leftSize = monoSize;
            var rightSize = monoSize;
            if (hasXrPass)
            {
                pass.GetRenderParameter(camera, 0, out var leftEye);
                leftSize = ViewportPixels(pass, leftEye.viewport);
                rightSize = leftSize;
                if (pass.GetRenderParameterCount() > 1)
                {
                    pass.GetRenderParameter(camera, 1, out var rightEye);
                    rightSize = ViewportPixels(pass, rightEye.viewport);
                }
            }
            return new GaussianSplatCameraState(view, projection, rightView, rightProjection, leftSize, rightSize,
                stereo ? 2 : 1, eyeIndex, hasXrPass && GaussianRenderTargets.IsInstancedStereo(pass) ? 2 : 1);
        }
    }
}
