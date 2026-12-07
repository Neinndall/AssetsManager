using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using AssetsManager.Views.Models.Viewer;
using Material.Icons;

namespace AssetsManager.Views.Controls.Viewer
{
    public static class StudioConverters
    {
        private static readonly IBrush BrushAccent = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush BrushMap = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush BrushMaterial = new SolidColorBrush(Color.Parse("#F59E0B"));
        private static readonly IBrush BrushChunk = new SolidColorBrush(Color.Parse("#10B981"));
        private static readonly IBrush BrushPlaceable = new SolidColorBrush(Color.Parse("#A78BFA"));
        private static readonly IBrush BrushCharacter = new SolidColorBrush(Color.Parse("#EC4899"));
        private static readonly IBrush BrushClip = new SolidColorBrush(Color.Parse("#F43F5E"));
        private static readonly IBrush BrushParticle = new SolidColorBrush(Color.Parse("#A855F7"));
        private static readonly IBrush BrushOrange = new SolidColorBrush(Color.Parse("#F59E0B"));
        private static readonly IBrush BrushPrimary = new SolidColorBrush(Color.Parse("#F1F5F9"));
        private static readonly IBrush BrushMuted = new SolidColorBrush(Color.Parse("#64748B"));
        private static readonly IBrush BrushTransparent = Brushes.Transparent;
        private static readonly IBrush BrushCard = new SolidColorBrush(Color.Parse("#111722"));
        private static readonly IBrush BrushLaneDefault = new SolidColorBrush(Color.Parse("#07000000"));
        private static readonly IBrush BrushLaneSelected = new SolidColorBrush(Color.Parse("#1A38BDF8"));
        private static readonly IBrush BrushLaneBorderDefault = new SolidColorBrush(Color.Parse("#18FFFFFF"));

        public static readonly IValueConverter IntGreaterThanZero =
            new FuncValueConverter<int, bool>(v => v > 0);

        public static readonly IValueConverter IntEqualsZero =
            new FuncValueConverter<int, bool>(v => v == 0);

        public static readonly IValueConverter HiddenToOpacity =
            new FuncValueConverter<bool, double>(isHidden => isHidden ? 0.5 : 1.0);

        public static readonly IValueConverter VisibleToOpacity =
            new FuncValueConverter<bool, double>(isVisible => isVisible ? 1.0 : 0.5);

        public static readonly IValueConverter PlayableToOpacity =
            new FuncValueConverter<bool, double>(isPlayable => isPlayable ? 1.0 : 0.55);

        public static readonly IValueConverter MutedToOpacity =
            new FuncValueConverter<bool, double>(isMuted => isMuted ? 0.38 : 1.0);

        public static readonly IValueConverter OpenAddText =
            new FuncValueConverter<bool, string>(hasProject => hasProject ? "Add" : "Open");

        public static readonly IValueConverter OpenAddTooltip =
            new FuncValueConverter<bool, string>(hasProject => hasProject ? "Add folder to project" : "Open project folder");

        public static readonly IValueConverter OpenAddIcon =
            new FuncValueConverter<bool, MaterialIconKind>(hasProject => hasProject ? MaterialIconKind.FolderPlusOutline : MaterialIconKind.FolderOpenOutline);

        public static readonly IValueConverter HiddenToEyeIcon =
            new FuncValueConverter<bool, MaterialIconKind>(isHidden => isHidden ? MaterialIconKind.EyeOff : MaterialIconKind.Eye);

        public static readonly IValueConverter VisibleToEyeIcon =
            new FuncValueConverter<bool, MaterialIconKind>(isVisible => isVisible ? MaterialIconKind.Eye : MaterialIconKind.EyeOff);

        public static readonly IValueConverter MutedToEyeOutlineIcon =
            new FuncValueConverter<bool, MaterialIconKind>(isMuted => isMuted ? MaterialIconKind.EyeOffOutline : MaterialIconKind.EyeOutline);

        public static readonly IValueConverter VisibleToTextBrush =
            new FuncValueConverter<bool, IBrush>(isVisible => isVisible ? BrushPrimary : BrushMuted);

        public static readonly IValueConverter WorkspaceTabIcon =
            new FuncValueConverter<StudioWorkspaceTabKind, MaterialIconKind>(kind =>
                kind == StudioWorkspaceTabKind.Map ? MaterialIconKind.Map : MaterialIconKind.PaletteOutline);

        public static readonly IValueConverter WorkspaceTabBrush =
            new FuncValueConverter<StudioWorkspaceTabKind, IBrush>(kind =>
                kind == StudioWorkspaceTabKind.Map ? BrushMap : BrushAccent);

        public static readonly IValueConverter TabSelectedBackground =
            new FuncValueConverter<bool, IBrush>(selected => selected ? BrushCard : BrushTransparent);

        public static readonly IValueConverter TabSelectedBorder =
            new FuncValueConverter<bool, IBrush>(selected => selected ? BrushAccent : BrushTransparent);

        public static readonly IValueConverter ClipIcon =
            new FuncValueConverter<bool, MaterialIconKind>(isBindPose =>
                isBindPose ? MaterialIconKind.HumanHandsup : MaterialIconKind.MotionPlayOutline);

        public static readonly IValueConverter ClipBrush =
            new FuncValueConverter<bool, IBrush>(isBindPose => isBindPose ? BrushMuted : BrushAccent);

        public static readonly IValueConverter ActorIcon =
            new FuncValueConverter<bool, MaterialIconKind>(isFocused =>
                isFocused ? MaterialIconKind.AccountEdit : MaterialIconKind.AccountOutline);

        public static readonly IValueConverter ActorBrush =
            new FuncValueConverter<bool, IBrush>(isFocused => isFocused ? BrushAccent : BrushOrange);

        public static readonly IValueConverter SyncHintText =
            new FuncValueConverter<bool, string>(canSync =>
                canSync ? "Link actors in this scene." : "Add an actor to enable sync.");

        public static readonly IValueConverter LaneSelectedBackground =
            new FuncValueConverter<bool, IBrush>(selected => selected ? BrushLaneSelected : BrushLaneDefault);

        public static readonly IValueConverter LaneSoloBorder =
            new FuncValueConverter<bool, IBrush>(solo => solo ? BrushAccent : BrushLaneBorderDefault);

        public static readonly IValueConverter SoloButtonBorder =
            new FuncValueConverter<bool, IBrush>(solo => solo ? BrushAccent : BrushTransparent);

        public static readonly IValueConverter MapNodeIcon =
            new FuncValueConverter<MapBrowserNodeKind, MaterialIconKind>(kind => kind switch
            {
                MapBrowserNodeKind.Map => MaterialIconKind.Map,
                MapBrowserNodeKind.Geometry => MaterialIconKind.VectorPolygon,
                MapBrowserNodeKind.Materials => MaterialIconKind.PaletteOutline,
                MapBrowserNodeKind.Material => MaterialIconKind.CircleSlice8,
                MapBrowserNodeKind.Chunks => MaterialIconKind.LayersOutline,
                MapBrowserNodeKind.Chunk => MaterialIconKind.PackageVariantClosed,
                MapBrowserNodeKind.Placeable => MaterialIconKind.CubeOutline,
                MapBrowserNodeKind.Characters => MaterialIconKind.AccountGroupOutline,
                MapBrowserNodeKind.CharacterSkin => MaterialIconKind.AccountOutline,
                MapBrowserNodeKind.CharacterPlacement => MaterialIconKind.MapMarkerOutline,
                MapBrowserNodeKind.Clips => MaterialIconKind.MoviePlayOutline,
                MapBrowserNodeKind.Clip => MaterialIconKind.PlayOutline,
                MapBrowserNodeKind.Particles => MaterialIconKind.AutoAwesome,
                MapBrowserNodeKind.ParticleSystem => MaterialIconKind.Creation,
                MapBrowserNodeKind.ParticlePlacement => MaterialIconKind.Sparkles,
                _ => MaterialIconKind.Map
            });

        public static readonly IValueConverter MapNodeBrush =
            new FuncValueConverter<MapBrowserNodeKind, IBrush>(kind => kind switch
            {
                MapBrowserNodeKind.Map or MapBrowserNodeKind.Geometry => BrushMap,
                MapBrowserNodeKind.Materials or MapBrowserNodeKind.Material => BrushMaterial,
                MapBrowserNodeKind.Chunks or MapBrowserNodeKind.Chunk => BrushChunk,
                MapBrowserNodeKind.Placeable => BrushPlaceable,
                MapBrowserNodeKind.Characters or MapBrowserNodeKind.CharacterSkin or MapBrowserNodeKind.CharacterPlacement => BrushCharacter,
                MapBrowserNodeKind.Clips or MapBrowserNodeKind.Clip => BrushClip,
                MapBrowserNodeKind.Particles or MapBrowserNodeKind.ParticleSystem or MapBrowserNodeKind.ParticlePlacement => BrushParticle,
                _ => BrushMap
            });

        public static readonly IMultiValueConverter PlayPauseReplayIcon = new PlayPauseReplayIconConverter();
        public static readonly IMultiValueConverter EmptyBrowserVisible = new EmptyBrowserVisibleConverter();
        public static readonly IMultiValueConverter ControllerLabelBrush = new ControllerLabelBrushConverter();

        private sealed class PlayPauseReplayIconConverter : IMultiValueConverter
        {
            public object Convert(IList<object> values, Type targetType, object parameter, CultureInfo culture)
            {
                bool isPlaying = values.Count > 0 && values[0] is true;
                bool isReplay = values.Count > 1 && values[1] is true;
                if (isPlaying) return MaterialIconKind.Pause;
                return isReplay ? MaterialIconKind.Replay : MaterialIconKind.Play;
            }
        }

        private sealed class EmptyBrowserVisibleConverter : IMultiValueConverter
        {
            public object Convert(IList<object> values, Type targetType, object parameter, CultureInfo culture)
            {
                int count = values.Count > 0 && values[0] is int c ? c : 0;
                bool isLoading = values.Count > 1 && values[1] is true;
                return count == 0 && !isLoading;
            }
        }

        private sealed class ControllerLabelBrushConverter : IMultiValueConverter
        {
            public object Convert(IList<object> values, Type targetType, object parameter, CultureInfo culture)
            {
                bool isVisible = values.Count > 0 && values[0] is true;
                bool isOverridden = values.Count > 1 && values[1] is true;
                if (isOverridden) return BrushAccent;
                return isVisible ? BrushPrimary : BrushMuted;
            }
        }
    }
}
