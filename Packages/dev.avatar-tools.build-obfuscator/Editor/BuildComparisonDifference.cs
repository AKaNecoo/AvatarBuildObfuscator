// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildComparison
    {
        public Texture2D Heatmap { get; private set; }
        public int DifferenceThreshold { get; private set; } = 3;
        public int ChangedPixels { get; private set; }
        public int PeakDelta { get; private set; }
        public bool HasPreviewDetail { get; private set; }
        private byte[] deltas;

        // RGB in the two displayed buffers, before drawing geometry markers.
        // The result belongs to the current view, never to the build verdict.
        private void MeasurePreview()
        {
            if (Heatmap == null)
            {
                Heatmap = new Texture2D(PreviewSize, PreviewSize, TextureFormat.RGBA32, false)
                    { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
                transient.Add(Heatmap);
                deltas = new byte[PreviewSize * PreviewSize];
            }
            var a = previews[0].GetRawTextureData<Color32>();
            var b = previews[1].GetRawTextureData<Color32>();
            PeakDelta = 0;
            HasPreviewDetail = false;
            for (int i = 0; i < deltas.Length; i++)
            {
                var x = a[i]; var y = b[i];
                int peak = Math.Max(Math.Abs(x.r - y.r), Math.Max(Math.Abs(x.g - y.g), Math.Abs(x.b - y.b)));
                deltas[i] = (byte)peak;
                PeakDelta = Math.Max(PeakDelta, peak);
                if (!HasPreviewDetail)
                    HasPreviewDetail = x.r != a[0].r || x.g != a[0].g || x.b != a[0].b ||
                        y.r != b[0].r || y.g != b[0].g || y.b != b[0].b;
            }
            SetDifferenceThreshold(DifferenceThreshold);
        }

        public void SetDifferenceThreshold(int value)
        {
            DifferenceThreshold = Mathf.Clamp(value, 0, 255);
            if (Heatmap == null) return;
            ChangedPixels = 0;
            var pixels = Heatmap.GetRawTextureData<Color32>();
            for (int i = 0; i < deltas.Length; i++)
            {
                int d = deltas[i];
                if (d <= DifferenceThreshold)
                {
                    pixels[i] = new Color32(18, 20, 26, 255);
                    continue;
                }
                ChangedPixels++;
                // Yellow to red, with a fixed scale to compare poses and thresholds.
                pixels[i] = new Color32(255, (byte)(235 - d * 210 / 255), 20, 255);
            }
            Heatmap.Apply(false);
        }

        private void ClearDifference()
        {
            Heatmap = null;
            deltas = null;
            PeakDelta = ChangedPixels = 0;
            HasPreviewDetail = false;
        }
    }
}
