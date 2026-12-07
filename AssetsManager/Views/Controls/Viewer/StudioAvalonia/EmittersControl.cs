using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Interactivity;
using Avalonia.Controls;

using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views.Controls.Viewer
{
    public partial class StudioControl
    {
        internal void EmitterLane_MouseLeftButtonDown(object sender, PointerPressedEventArgs e)
        {
            if (sender is not Control { DataContext: VfxEmitterDiagnosticItem item }) return;
            _model.SelectedEmitter = item;
            Focus();
        }

        internal void EmitterSolo_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: VfxEmitterDiagnosticItem item })
                ToggleEmitterSolo(item);
        }

        internal void EmitterMute_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: VfxEmitterDiagnosticItem item })
                ToggleEmitterMuted(item);
        }

        private void ToggleEmitterSolo(VfxEmitterDiagnosticItem item)
        {
            if (item == null) return;
            _vfxRenderer?.SetAllEmittersVisibility(true);
            item.IsSolo = !item.IsSolo;
        }

        private void ToggleEmitterMuted(VfxEmitterDiagnosticItem item)
        {
            if (item == null) return;
            _vfxRenderer?.SetAllEmittersVisibility(true);
            item.IsMuted = !item.IsMuted;
        }

        internal void ToggleSoloAll_Click(object sender, RoutedEventArgs e)
        {
            if (_model.Emitters.Count == 0) return;
            bool newSolo = !_model.Emitters.All(emitter => emitter.IsSolo);
            _vfxRenderer?.SetAllEmittersVisibility(true);
            try
            {
                _isBulkEmitterStateChange = true;
                foreach (VfxEmitterDiagnosticItem emitter in _model.Emitters)
                    emitter.IsSolo = newSolo;
            }
            finally
            {
                _isBulkEmitterStateChange = false;
            }
            UpdateEmittersVisibility();
        }

        internal void ToggleMuteAll_Click(object sender, RoutedEventArgs e)
        {
            if (_model.Emitters.Count == 0) return;
            bool newMute = !_model.Emitters.All(emitter => emitter.IsMuted);
            try
            {
                _isBulkEmitterStateChange = true;
                foreach (VfxEmitterDiagnosticItem emitter in _model.Emitters)
                    emitter.IsMuted = newMute;
            }
            finally
            {
                _isBulkEmitterStateChange = false;
            }

            _vfxRenderer?.SetAllEmittersVisibility(!newMute);
            UpdateEmittersVisibility();
        }

        private void UpdateEmittersVisibility()
        {
            bool hasSolo = _model.Emitters.Any(em => em.IsSolo);
            _model.HasAnySolo = hasSolo;

            foreach (var emitter in _model.Emitters)
            {
                bool visible;
                if (hasSolo)
                {
                    visible = emitter.IsSolo && !emitter.IsMuted;
                }
                else
                {
                    visible = !emitter.IsMuted;
                }
                emitter.IsEnabled = visible;
                _vfxRenderer?.SetEmitterVisibility(emitter.SourceOrder, visible);
            }

            _model.IsAllMuted = _model.Emitters.Count > 0 && _model.Emitters.All(em => em.IsMuted);
        }

        internal void EmitterFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyEmitterFilter();
        }

        internal void ClearEmitterFilter_Click(object sender, RoutedEventArgs e)
        {
            if (_model != null)
            {
                _model.EmitterFilterText = string.Empty;
            }
            ApplyEmitterFilter();
        }

        private void ApplyEmitterFilter()
        {
            if (_model?.Emitters == null) return;
            string query = _model.EmitterFilterText?.Trim() ?? string.Empty;
            foreach (var emitter in _model.Emitters)
            {
                emitter.IsFilterMatch = string.IsNullOrEmpty(query) ||
                    (emitter.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
            }
        }

        private const double RulerLoopDragThreshold = 4d;
        private bool _isRulerDragging;
        private bool _isRulerCreatingLoop;
        private double _rulerPressX;

        private static string DescribeTextureSources(VfxEmitterDefinition emitter)
        {
            if (emitter is null) return "N/A";

            var sources = new List<string>();
            bool hasVisualTexture = !string.IsNullOrWhiteSpace(emitter.TexturePath) ||
                                    !string.IsNullOrWhiteSpace(emitter.TextureMultPath);
            AddTextureSource(sources, "Base", emitter.TexturePath);
            AddTextureSource(sources, "Mult", emitter.TextureMultPath);
            AddTextureSource(sources, "Distortion", emitter.Distortion?.NormalMapTexturePath);
            AddTextureSource(sources, "Erosion", emitter.AlphaErosion?.TexturePath);
            AddTextureSource(sources, "Reflection", emitter.Reflection?.TexturePath);
            AddTextureSource(sources, "Palette", emitter.PaletteDefinition?.PaletteTexturePath);
            if (!hasVisualTexture || !string.Equals(
                    emitter.ParticleColorTexturePath,
                    "ASSETS/Shared/Particles/DefaultColorOverlifetime.dds",
                    StringComparison.OrdinalIgnoreCase))
            {
                AddTextureSource(sources, "Color LUT", emitter.ParticleColorTexturePath);
            }
            return sources.Count == 0 ? "N/A" : string.Join(" | ", sources);
        }

        private static (string Status, Brush Brush) DescribeTextureStatus(
            VfxEmitterDefinition emitter,
            Bitmap texture)
        {
            if (texture != null) return ("Resolved", new SolidColorBrush(Colors.LightGreen));
            if (!string.IsNullOrWhiteSpace(emitter.TexturePath)) return ("MISSING", new SolidColorBrush(Colors.OrangeRed));
            if (!string.IsNullOrWhiteSpace(emitter.TextureMultPath)) return ("Mult stage", new SolidColorBrush(Colors.DarkOrange));
            if (!string.IsNullOrWhiteSpace(emitter.Distortion?.NormalMapTexturePath))
                return ("Distortion stage", new SolidColorBrush(Colors.DarkOrange));
            if (!string.IsNullOrWhiteSpace(emitter.ParticleColorTexturePath))
                return ("LUT only", new SolidColorBrush(Colors.DarkOrange));
            return ("None", new SolidColorBrush(Colors.Gray));
        }

        private static void AddTextureSource(List<string> sources, string role, string path)
        {
            if (!string.IsNullOrWhiteSpace(path))
                sources.Add($"{role}: {path}");
        }
    }
}
