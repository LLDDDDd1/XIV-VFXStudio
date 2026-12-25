using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VFXEditor.Formats.AvfxFormat.Curve;
using VfxEditor.Formats.AvfxFormat.Curve;
using VfxEditor.Localization;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;
using VfxEditor.Standalone.Editor;
using VfxEditor.Data.Command;
using VfxEditor.Parsing;
using static VfxEditor.AvfxFormat.Enums;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// The curves of the selected nodes in one graph, as Spine's graph view has them: a tree of channels on the left to show
/// or hide, every shown curve drawn together on the right, a ruler with a mark at each key, and keys that are picked,
/// dragged in time and value, added with a double click and removed with Delete.
/// </summary>
internal sealed class CurveGraph( EffectSelection selection ) {
    /// <summary>One line in the graph: a scalar curve, or one of the red, green and blue of a colour curve.</summary>
    internal sealed record Channel( AvfxNode Node, string Label, AvfxCurveData Curve, int Part, uint Color, AvfxCurveBase? Group = null ) {
        public float Value( AvfxCurveKey key ) => key.Data.Value[Part];
        public bool Angle => Curve.Type == CurveType.Angle;
        /// <summary>As people read it: degrees for angles.</summary>
        public float Shown( float raw ) => Angle ? raw * 180 / MathF.PI : raw;
        public float Raw( float shown ) => Angle ? shown * MathF.PI / 180 : shown;
        public string Unit => UnitOf( Curve, Group );
        public string Key => $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode( Curve )}:{Part}";
    }

    /// <summary>
    /// The unit a curve's values are read in. The file states none: angles, scales, counts and frames are certain; distances
    /// and speeds are as the preview works them out (one unit a metre, a speed what is moved each frame).
    /// </summary>
    internal static string UnitOf( AvfxCurveData curve, AvfxCurveBase? group ) {
        if( curve.Type == CurveType.Angle ) return "°";
        var name = $"{group?.Name} {curve.Name}";
        if( name.Contains( "Scale" ) ) return Gui.T( " 倍¦×" );
        if( name.Contains( "Speed" ) || name.Contains( "Velocity" ) ) return Gui.T( " 米/帧¦ m/frame" );
        if( name.Contains( "Gravity" ) ) return Gui.T( " 米/帧²¦ m/frame²" );
        if( name.Contains( "Interval" ) ) return Gui.T( " 帧¦ frames" );
        if( name.Contains( "Create Count" ) ) return Gui.T( " 个¦" );
        if( name.Contains( "Position" ) || name.Contains( "Radius" ) || name.Contains( "Length" ) || name.Contains( "Distance" ) ) return Gui.T( " 米¦ m" );
        return "";
    }

    /// <summary>Why a unit is what it is, for the ones the preview assumed.</summary>
    internal static string? UnitNote( string unit ) => unit.Contains( "米" ) || unit.Contains( "m" ) && !unit.Contains( "×" )
        ? Gui.T( "单位按预览的算法标注：1 = 1 米，速度是每帧移动的距离¦Units as the preview works them out: 1 = a metre, speeds per frame" ) : null;

    private readonly HashSet<string> Hidden = [];
    /// <summary>The curve being worked on (picked in the list, clicked in the graph or in the timeline): drawn thicker, its values along the left.</summary>
    private string? FocusKey;
    /// <summary>Each curve's value range as last drawn: it only grows when a value goes past it, so editing a key does not rescale the curve. F starts afresh.</summary>
    private readonly Dictionary<string, (float Low, float High)> Kept = [];
    private readonly HashSet<(Channel Channel, AvfxCurveKey Key)> Picked = [];
    private bool ShowAll, Shared;
    private float FirstFrame, PixelsPerFrame = 0, ValueMiddle, ValueSpan = 2;
    private int LastFile;

    // What the mouse is doing
    private enum Drag { None, Keys, Box, Pan, Ruler }
    private Drag Doing;
    private Vector2 From;
    private Channel? Menu;
    private AvfxCurveKey? MenuKey;

    private static readonly uint[] Palette = [0xFF5AD25A, 0xFF4A9CF0, 0xFFE0A040, 0xFFD070D0, 0xFF60D0D0, 0xFFF0F070, 0xFF8080FF, 0xFFA0E0A0];
    private static readonly uint[] Axes = [0xFF5050E8, 0xFF50D050, 0xFFF0A040]; // red, green, blue in ABGR

    // ===== The channels =====

    /// <summary>
    /// One place a node keeps curves, ordered Data -> Animation -> UV Sets -> Textures (#21).
    /// Category groups related sections (e.g. UV0..UV3 under "UV 集", textures under "贴图").
    /// </summary>
    internal sealed record Section( string Title, string Short, List<AvfxCurveBase> Items, bool Animation = false, string? Category = null );

    private static readonly Dictionary<Type, System.Reflection.FieldInfo[]> CurveFields = [];

    /// <summary>The curves an object holds, in the order the file declares them (as its tabs list them).</summary>
    internal static List<AvfxCurveBase> CurvesIn( object? owner ) {
        if( owner == null ) return [];
        var type = owner.GetType();
        if( !CurveFields.TryGetValue( type, out var fields ) )
            CurveFields[type] = fields = [.. type.GetFields( System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance )
                .Where( f => typeof( AvfxCurveBase ).IsAssignableFrom( f.FieldType ) ).OrderBy( f => f.MetadataToken )];
        return [.. fields.Select( f => f.GetValue( owner ) ).OfType<AvfxCurveBase>()];
    }

    internal static List<Section> Sections( AvfxNode node ) {
        var list = new List<Section>();
        void Add( string title, string brief, IEnumerable<AvfxCurveBase> items, bool animation = false, string? category = null ) {
            var curves = items.ToList();
            if( curves.Count > 0 ) list.Add( new( Gui.T( title ), Gui.T( brief ), curves, animation, category == null ? null : Gui.T( category ) ) );
        }
        AvfxData? Data( AvfxData? d0 ) => d0 is { } d && ( !d.Optional || d.IsAssigned() ) ? d : null;
        switch( node ) {
            case AvfxParticle p:
                Add( "数据¦Data", "数据¦Data", CurvesIn( Data( p.GetData() ) ) );
                Add( "动画¦Animation", "动画¦Anim", p.AnimationSplitDisplay.Items.OfType<AvfxCurveBase>(), true );
                for( var i = 0; i < p.UvSets.Count; i++ ) Add( $"UV{i}¦UV{i}", $"UV{i}¦UV{i}", CurvesIn( p.UvSets[i] ), category: "UV 集¦UV Sets" );
                foreach( var texture in new AvfxParticleAttribute[] { p.TC1, p.TC2, p.TC3, p.TC4, p.TN, p.TR, p.TD, p.TP } )
                    if( texture.IsAssigned() ) Add( $"{UiText.Text( texture.GetDefaultText() )}¦{texture.GetDefaultText()}", UiText.Text( texture.GetDefaultText() ), CurvesIn( texture ), category: "贴图¦Textures" );
                break;
            case AvfxEmitter e:
                Add( "数据¦Data", "数据¦Data", CurvesIn( Data( e.GetData() ) ) );
                Add( "动画¦Animation", "动画¦Anim", e.AnimationSplitDisplay.Items.OfType<AvfxCurveBase>(), true );
                break;
            case AvfxEffector f:
                Add( "数据¦Data", "数据¦Data", CurvesIn( Data( f.GetData() ) ) );
                break;
            case AvfxBinder b:
                Add( "数据¦Data", "数据¦Data", CurvesIn( Data( b.GetData() ) ) );
                foreach( var prop in new[] { b.PropStart, b.Prop1, b.Prop2, b.PropGoal } )
                    if( prop.IsAssigned() ) Add( $"{EffectNames.Of( prop, prop.Name )}¦{prop.Name}", EffectNames.Of( prop, prop.Name ), CurvesIn( prop ), category: "属性¦Properties" );
                break;
        }
        return list;
    }

    internal static IEnumerable<AvfxItem> Curves( AvfxNode node ) => Sections( node ).SelectMany( s => s.Items );

    /// <summary>Every curve of a node, named with where it is when that is not the Animation tab.</summary>
    internal static List<Channel> ChannelsOf( AvfxNode node ) {
        var list = new List<Channel>();
        var colour = 0;
        foreach( var section in Sections( node ) ) list.AddRange( ChannelsOf( node, section, section.Animation ? "" : section.Short + " · ", ref colour ) );
        return list;
    }

    internal static List<Channel> ChannelsOf( AvfxNode node, Section section ) { var colour = 0; return ChannelsOf( node, section, "", ref colour ); }

    private static List<Channel> ChannelsOf( AvfxNode node, Section section, string prefix, ref int colour ) {
        var list = new List<Channel>();
        var next = colour;
        void Add( string label, AvfxCurveData curve, AvfxCurveBase? group ) {
            label = prefix + label;
            if( !CurveEval.Has( curve ) ) return;
            if( curve.IsColor ) for( var i = 0; i < 3; i++ ) list.Add( new( node, $"{label} {"RGB"[i]}", curve, i, Axes[i], group ) );
            else {
                var axis = curve.Name.Replace( "R", "" ) is { Length: 1 } a && "XYZ".Contains( a[0] ) ? "XYZ".IndexOf( a[0] ) : -1;
                list.Add( new( node, label, curve, 2, axis >= 0 ? Axes[axis] : Palette[next++ % Palette.Length], group ) );
            }
        }
        foreach( var item in section.Items ) {
            if( item is AvfxCurveData data ) Add( EffectNames.Of( data, data.Name ), data, null );
            else foreach( var part in EffectBatch.Children( item ).OfType<AvfxCurveData>() ) Add( $"{EffectNames.Of( item, item.Name )} {EffectNames.Of( part, part.Name )}", part, item );
        }
        colour = next;
        return list;
    }

    /// <summary>The colour of a node's curve in the graph (the first of its lines, for a colour's red, green and blue).</summary>
    internal static uint ColourOf( AvfxNode node, AvfxCurveData curve ) {
        var idx = 0;
        foreach( var section in Sections( node ) ) {
            foreach( var item in section.Items ) {
                if( item is AvfxCurveData data ) {
                    if( !CurveEval.Has( data ) ) continue;
                    if( ReferenceEquals( data, curve ) ) return Hue( idx );
                    idx += data.IsColor ? 3 : 1;
                }
                else {
                    foreach( var part in EffectBatch.Children( item ).OfType<AvfxCurveData>() ) {
                        if( !CurveEval.Has( part ) ) continue;
                        if( ReferenceEquals( part, curve ) ) return Hue( idx );
                        idx += part.IsColor ? 3 : 1;
                    }
                }
            }
        }
        return 0xFFC8C8C8;
    }

    /// <summary>Fills the graph colour for every assigned curve on a node in a single O(N) pass.</summary>
    internal static void FillColours( AvfxNode node, List<Section> sections, Dictionary<AvfxCurveData, uint> target ) {
        var idx = 0;
        foreach( var section in sections ) {
            foreach( var item in section.Items ) {
                if( item is AvfxCurveData data ) {
                    if( !CurveEval.Has( data ) ) continue;
                    target[data] = Hue( idx );
                    idx += data.IsColor ? 3 : 1;
                }
                else {
                    foreach( var part in EffectBatch.Children( item ).OfType<AvfxCurveData>() ) {
                        if( !CurveEval.Has( part ) ) continue;
                        target[part] = Hue( idx );
                        idx += part.IsColor ? 3 : 1;
                    }
                }
            }
        }
    }

    private static uint Hue( int index ) {
        var h = index * 0.618034f % 1 * 6;
        var (s, v) = (index / 12 % 2 == 0 ? 0.8f : 0.5f, 1f);
        var f = h - MathF.Floor( h );
        float p = v * ( 1 - s ), q = v * ( 1 - s * f ), t = v * ( 1 - s * ( 1 - f ) );
        var (r, g, b) = ( int )h switch { 0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t), 3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q) };
        return 0xFF000000 | ( uint )( b * 255 ) << 16 | ( uint )( g * 255 ) << 8 | ( uint )( r * 255 );
    }

    private static float At( Channel channel, float t ) {
        if( !channel.Curve.IsColor ) return CurveEval.Eval( channel.Curve, t, 0 );
        var keys = channel.Curve.Keys;
        if( t <= keys[0].Time.Value ) return channel.Value( keys[0] );
        for( var i = 0; i < keys.Count - 1; i++ ) {
            var (a, b) = (keys[i], keys[i + 1]);
            if( t > b.Time.Value ) continue;
            if( a.Type.Value == KeyType.Step || b.Time.Value == a.Time.Value ) return channel.Value( a );
            var f = ( t - a.Time.Value ) / ( b.Time.Value - a.Time.Value );
            return channel.Value( a ) + ( channel.Value( b ) - channel.Value( a ) ) * f;
        }
        return channel.Value( keys[^1] );
    }

    // ===== Samples, kept until the curve or the view changes =====

    /// <summary>What a curve's drawing depends on: its keys and what it does past them.</summary>
    private static int Signature( Channel c ) {
        var curve = c.Curve;
        var hash = new HashCode();
        hash.Add( c.Part );
        hash.Add( curve.PreBehavior.IsAssigned() ? curve.PreBehavior.Value : CurveBehavior.Const );
        hash.Add( curve.PostBehavior.IsAssigned() ? curve.PostBehavior.Value : CurveBehavior.Const );
        foreach( var k in curve.Keys ) { hash.Add( k.Time.Value ); hash.Add( k.Type.Value ); hash.Add( k.Data.Value ); }
        return hash.ToHashCode();
    }

    private sealed class Samples {
        public int Signature, CheckedFrame = -1;
        public float First, PixelsPerFrame, Width;
        public readonly List<Vector2> Points = []; // (frame, value)
        public (float Low, float High)? Range;
    }

    private readonly Dictionary<(AvfxCurveData, int), Samples> Sampled = [];

    private int SampledFrame = -1;

    private Samples Cached( Channel c ) {
        if( Sampled.TryGetValue( (c.Curve, c.Part), out var seen ) && SampledFrame == ImGui.GetFrameCount() && seen.CheckedFrame == SampledFrame ) return seen;
        SampledFrame = ImGui.GetFrameCount();
        var signature = Signature( c );
        if( !Sampled.TryGetValue( (c.Curve, c.Part), out var known ) ) Sampled[(c.Curve, c.Part)] = known = new() { Signature = signature, PixelsPerFrame = -1 };
        else if( known.Signature != signature ) (known.Signature, known.PixelsPerFrame, known.Range) = (signature, -1, null);
        known.CheckedFrame = SampledFrame;
        return known;
    }

    /// <summary>The curve's own value range, with room above and below: where the line goes between keys too, as a bent smooth curve can go past them.</summary>
    private (float Low, float High) RangeOf( Channel c ) {
        var known = Cached( c );
        if( known.Range is { } range ) return range;
        var keys = c.Curve.Keys;
        float low = float.MaxValue, high = float.MinValue;
        foreach( var k in keys ) { var v = c.Value( k ); (low, high) = (MathF.Min( low, v ), MathF.Max( high, v )); }
        if( keys.Count > 1 && keys[^1].Time.Value > keys[0].Time.Value ) {
            var (first, last) = (keys[0].Time.Value, keys[^1].Time.Value);
            for( var n = 0; n <= 64; n++ ) { var v = At( c, first + ( last - first ) * n / 64f ); (low, high) = (MathF.Min( low, v ), MathF.Max( high, v )); }
        }
        if( high - low < 1e-5f ) (low, high) = (low - 1, high + 1);
        var pad = ( high - low ) * 0.1f;
        known.Range = (low - pad, high + pad);
        return known.Range.Value;
    }

    /// <summary>
    /// Points along the curve across the view, in frames and values. A curve with no smooth parts that holds still
    /// past its ends is exact with the points at its keys; the rest are sampled every few pixels.
    /// </summary>
    private List<Vector2> SamplesOf( Channel c, float first, float width, float pixelsPerFrame ) {
        var known = Cached( c );
        if( known.PixelsPerFrame == pixelsPerFrame && known.First == first && known.Width == width ) return known.Points;
        (known.First, known.PixelsPerFrame, known.Width) = (first, pixelsPerFrame, width);
        var points = known.Points;
        points.Clear();
        var keys = c.Curve.Keys;
        var last = first + width / pixelsPerFrame;
        bool Holds( AvfxCurveData curve ) => ( curve.PreBehavior.IsAssigned() ? curve.PreBehavior.Value : CurveBehavior.Const ) is not (CurveBehavior.Repeat or CurveBehavior.Add)
            && ( curve.PostBehavior.IsAssigned() ? curve.PostBehavior.Value : CurveBehavior.Const ) is not (CurveBehavior.Repeat or CurveBehavior.Add);
        var straight = c.Curve.IsColor || Holds( c.Curve ) && keys.Skip( 1 ).All( k => k.Type.Value != KeyType.Spline );
        if( straight ) {
            points.Add( new( first, At( c, first ) ) );
            foreach( var k in keys ) {
                var t = k.Time.Value;
                if( t <= first || t >= last ) continue;
                // Just before and at each key, so a step shows as a step
                points.Add( new( t - 1e-3f, At( c, t - 1e-3f ) ) );
                points.Add( new( t, At( c, t ) ) );
            }
            points.Add( new( last, At( c, last ) ) );
        }
        else {
            var step = 3 / pixelsPerFrame;
            for( var t = first; t < last + step; t += step ) points.Add( new( t, At( c, t ) ) );
        }
        return points;
    }

    /// <summary>The samples as one polyline on the screen.</summary>
    private readonly List<Vector2> Screen = [];

    private unsafe void Line( ImDrawListPtr draw, List<Vector2> samples, float left, float first, float pixelsPerFrame, float top, float height, float low, float high, uint color, float thick ) {
        Screen.Clear();
        var scale = height / ( high - low );
        foreach( var s in samples ) Screen.Add( new Vector2( left + ( s.X - first ) * pixelsPerFrame, top + height - ( s.Y - low ) * scale ) );
        if( Screen.Count < 2 ) return;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan( Screen );
        fixed( Vector2* at = span ) draw.AddPolyline( at, span.Length, color, ImDrawFlags.None, thick );
    }

    // ===== Drawing =====

    public void Draw() {
        if( selection.File is not { } file ) { Gui.TextDisabled( "先打开一个特效¦Open an effect first" ); return; }
        if( System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode( file ) != LastFile ) {
            (LastFile, PixelsPerFrame) = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode( file ), 0);
            Picked.Clear();
        }
        var building = FrameProfile.Now;
        var nodes = ( ShowAll || selection.Nodes.Count == 0 ? EffectBatch.All( file ) : selection.Nodes ).Where( n => n is AvfxParticle or AvfxEmitter ).Distinct().ToList();
        // Every line its own colour, far round the colour wheel from the one before it; by its place in its own node, so a
        // curve keeps its colour whatever else is shown, and the timeline marks its keys in the same colour
        var groups = nodes.Select( n => (Node: n, Channels: ChannelsOf( n )) ).Where( g => g.Channels.Count > 0 ).ToList()
            .Select( g => (g.Node, Channels: g.Channels.Select( ( c, i ) => c with { Color = Hue( i ) } ).ToList()) ).ToList();
        var all = groups.SelectMany( g => g.Channels ).ToList();
        var shown = all.Where( c => !Hidden.Contains( c.Key ) ).ToList();
        Picked.RemoveWhere( p => !shown.Contains( p.Channel ) || !p.Channel.Curve.Keys.Contains( p.Key ) );
        FrameProfile.Add( "  curves: list", building );

        Toolbar( file, shown );
        Shapes( file, shown );
        Inspector( file );
        var scale = ImGuiHelpers.GlobalScale;
        var tree = 230 * scale;
        ImGui.BeginChild( "##channels", new Vector2( tree, 0 ), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeX );
        FrameProfile.Time( "  curves: tree", () => Tree( groups ) );
        ImGui.EndChild();
        ImGui.SameLine();
        ImGui.BeginChild( "##graph", Vector2.Zero, ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse );
        FrameProfile.Time( "  curves: graph", () => Graph( file, shown ) );
        ImGui.EndChild();
    }

    private void Toolbar( AvfxFile file, List<Channel> shown ) {
        Playback.DrawBar();
        if( Gui.RadioButton( "选中的¦Selected", !ShowAll ) ) ShowAll = false;
        ImGui.SameLine();
        if( Gui.RadioButton( "全部¦All", ShowAll ) ) ShowAll = true;
        ImGui.SameLine();
        Gui.Checkbox( "统一刻度¦One scale", ref Shared );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "不勾选时每条曲线各自铺满高度（像 Spine）；勾选后用同一数值刻度，Ctrl+滚轮缩放数值¦Off: each curve fills the height, as in Spine. On: one value scale, Ctrl+wheel zooms it" );
        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.Expand, "适应（F）¦Fit (F)" ) ) Fit( shown );
        ImGui.SameLine();
        ImGui.BeginDisabled( Picked.Count == 0 );
        if( Gui.Tool( FontAwesomeIcon.Trash, "删除选中的关键帧（Delete）¦Delete the picked keys (Delete)" ) ) Remove( file );
        ImGui.EndDisabled();
        ImGui.SameLine();
        Gui.TextDisabled( Picked.Count > 0 ? $"已选 {Picked.Count} 个关键帧¦{Picked.Count} keys picked" : "双击曲线加关键帧，拖动改时间和数值¦Double click a curve to add a key; drag keys in time and value" );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "拖动关键帧：按住 Shift 只沿一个方向，按住 Alt 慢速微调\n方向键：←→ 一帧（Shift 五帧），↑↓ 一小步（Shift 大步，Alt 更细）\n选中平滑关键帧后拖动白色手柄改弧度\n滚轮缩放时间，Ctrl+滚轮缩放数值（统一刻度时），中键拖动平移，F 适应¦Dragging keys: Shift keeps to one direction, Alt is fine\nArrows: left/right a frame (Shift five), up/down a small step (Shift bigger, Alt finer)\nPick a smooth key and drag its white handles to bend the curve\nWheel zooms time, Ctrl+wheel values (one scale), middle drag pans, F fits" );
    }

    private void Tree( List<(AvfxNode Node, List<Channel> Channels)> groups ) {
        if( groups.Count == 0 ) { Gui.TextDisabled( "选中的节点没有曲线¦No curves on what is selected" ); return; }
        if( Gui.SmallButton( "全部显示¦Show all" ) ) Hidden.Clear();
        ImGui.SameLine();
        if( Gui.SmallButton( "全部隐藏¦Hide all" ) ) foreach( var c in groups.SelectMany( g => g.Channels ) ) Hidden.Add( c.Key );
        foreach( var (node, channels) in groups ) {
            ImGui.PushID( node.GetWorkspaceId() );
            var any = channels.Any( c => !Hidden.Contains( c.Key ) );
            if( ImGui.Checkbox( "##all", ref any ) ) foreach( var c in channels ) { if( any ) Hidden.Remove( c.Key ); else Hidden.Add( c.Key ); }
            ImGui.SameLine();
            var open = ImGui.TreeNodeEx( EffectSelection.NameOf( node ), ImGuiTreeNodeFlags.DefaultOpen | ImGuiTreeNodeFlags.SpanAvailWidth );
            if( open ) {
                for( var i = 0; i < channels.Count; i++ ) {
                    var c = channels[i];
                    ImGui.PushID( i );
                    var on = !Hidden.Contains( c.Key );
                    ImGui.PushStyleColor( ImGuiCol.CheckMark, c.Color );
                    if( ImGui.Checkbox( "##on", ref on ) ) { if( on ) Hidden.Remove( c.Key ); else Hidden.Add( c.Key ); }
                    ImGui.PopStyleColor();
                    ImGui.SameLine();
                    var clicked = ImGui.Selectable( c.Label, c.Key == FocusKey || Picked.Any( p => p.Channel == c ), ImGuiSelectableFlags.AllowDoubleClick );
                    if( clicked ) { FocusKey = c.Key; Picked.Clear(); Hidden.Remove( c.Key ); } // that curve is the one worked on
                    if( clicked && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) ) {
                        // A double click shows this one alone
                        foreach( var other in groups.SelectMany( g => g.Channels ) ) Hidden.Add( other.Key );
                        Hidden.Remove( c.Key );
                    }
                    ImGui.PopID();
                }
                ImGui.TreePop();
            }
            ImGui.PopID();
        }
    }

    private void Fit( List<Channel> shown ) {
        Kept.Clear();
        var size = ImGui.GetContentRegionAvail();
        var last = Math.Max( 10, shown.Count == 0 ? 30 : shown.Max( c => c.Curve.Keys[^1].Time.Value ) );
        FirstFrame = -2;
        PixelsPerFrame = MathF.Max( 0.5f, ( MathF.Max( 300, size.X - 250 * ImGuiHelpers.GlobalScale ) ) / ( last + 4 ) );
        var values = shown.SelectMany( c => c.Curve.Keys.Select( c.Value ).Concat( Enumerable.Range( 0, 33 ).Select( n => At( c, c.Curve.Keys[0].Time.Value + ( c.Curve.Keys[^1].Time.Value - c.Curve.Keys[0].Time.Value ) * n / 32f ) ) ) ).ToList();
        if( values.Count > 0 ) (ValueMiddle, ValueSpan) = ((values.Max() + values.Min()) / 2, MathF.Max( 0.01f, ( values.Max() - values.Min() ) * 1.25f ));
    }

    private void Graph( AvfxFile file, List<Channel> shown ) {
        var io = ImGui.GetIO();
        var draw = ImGui.GetWindowDrawList();
        var corner = ImGui.GetCursorScreenPos();
        var size = Vector2.Max( ImGui.GetContentRegionAvail(), new Vector2( 100, 80 ) );
        var ruler = ImGui.GetFrameHeight();
        if( PixelsPerFrame <= 0 ) Fit( shown );
        ImGui.InvisibleButton( "##canvas", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle );
        var hovered = ImGui.IsItemHovered();
        if( Playback.AutoKey ) ImGui.GetForegroundDrawList().AddRect( corner, corner + size, Playback.RecordColor, 0, 0, 2 ); // auto key on
        var top = corner.Y + ruler;
        var height = size.Y - ruler;

        float X( float frame ) => corner.X + ( frame - FirstFrame ) * PixelsPerFrame;
        float FrameAt( float x ) => FirstFrame + ( x - corner.X ) / PixelsPerFrame;
        // Each curve's own range, or the shared one
        var ranges = new Dictionary<Channel, (float Low, float High)>();
        foreach( var c in shown ) {
            if( Shared ) { ranges[c] = (ValueMiddle - ValueSpan / 2, ValueMiddle + ValueSpan / 2); continue; }
            var range = RangeOf( c );
            if( Kept.TryGetValue( c.Key, out var kept ) ) {
                if( range.Low < kept.Low || range.High > kept.High ) {
                    var span = MathF.Max( range.High, kept.High ) - MathF.Min( range.Low, kept.Low );
                    kept = (MathF.Min( kept.Low, range.Low - span * 0.15f ), MathF.Max( kept.High, range.High + span * 0.15f )); // room to go on
                    Kept[c.Key] = kept;
                }
                range = kept;
            }
            else Kept[c.Key] = range;
            ranges[c] = range;
        }
        float Y( Channel c, float v ) { var (low, high) = ranges[c]; return top + ( 1 - ( v - low ) / ( high - low ) ) * height; }
        float PerPixel( Channel c ) { var (low, high) = ranges[c]; return ( high - low ) / height; }

        // Background, frame grid and ruler
        draw.AddRectFilled( corner, corner + size, 0xFF262626 );
        draw.AddRectFilled( corner, new Vector2( corner.X + size.X, top ), 0xFF1C1C1C );
        var step = Playback.RulerStep( PixelsPerFrame, 40 );
        for( var f = ( int )MathF.Floor( FirstFrame / step ) * step; X( f ) < corner.X + size.X; f += step ) {
            if( X( f ) < corner.X ) continue;
            draw.AddLine( new Vector2( X( f ), top ), new Vector2( X( f ), corner.Y + size.Y ), f == 0 ? 0xFF606060 : 0xFF333333 );
            draw.AddText( new Vector2( X( f ) + 2, corner.Y + 1 ), 0xFFAAAAAA, Playback.Tick( f ) );
        }
        if( Shared ) foreach( var c in shown.Take( 1 ) ) draw.AddLine( new Vector2( corner.X, Y( c, 0 ) ), new Vector2( corner.X + size.X, Y( c, 0 ) ), 0xFF505050 );
        // A diamond on the ruler for every frame that has a key
        foreach( var time in shown.SelectMany( c => c.Curve.Keys.Select( k => k.Time.Value ) ).Distinct() ) {
            var at = new Vector2( X( time ), top - 5 );
            draw.AddQuadFilled( at + new Vector2( 0, -4 ), at + new Vector2( 4, 0 ), at + new Vector2( 0, 4 ), at + new Vector2( -4, 0 ), 0xFF3080F0 );
        }

        // Values along the left for the curve being worked on
        if( Playback.Jump is { Curve: AvfxCurveData jumped } && shown.FirstOrDefault( c => c.Curve == jumped ) is { } wanted ) FocusKey = wanted.Key;
        var focus = Picked.Select( p => p.Channel ).FirstOrDefault() ?? shown.FirstOrDefault( c => c.Key == FocusKey ) ?? ( shown.Count == 1 || Shared ? shown.FirstOrDefault() : null );
        if( focus != null ) for( var n = 0; n <= 4; n++ ) {
            var (low, high) = ranges[focus];
            var v = low + ( high - low ) * n / 4;
            var y = Y( focus, v );
            draw.AddLine( new Vector2( corner.X, y ), new Vector2( corner.X + size.X, y ), 0xFF303030 );
            draw.AddText( new Vector2( corner.X + 3, y - ImGui.GetTextLineHeight() - 1 ), focus.Color & 0xC0FFFFFF, $"{focus.Shown( v ):0.###}{focus.Unit}" );
        }

        // The curves, sampled per pixel, and their keys
        draw.PushClipRect( new Vector2( corner.X, top ), corner + size, true );
        var moving = Doing == Drag.Keys ? ImGui.GetMousePos() - From : Vector2.Zero;
        if( Doing == Drag.Keys ) {
            // Shift keeps to the way it mostly goes; Alt moves values a tenth as far
            if( io.KeyShift ) moving = MathF.Abs( moving.X ) > MathF.Abs( moving.Y ) ? moving with { Y = 0 } : moving with { X = 0 };
            if( io.KeyAlt ) moving.Y *= 0.1f;
        }
        var moveFrames = ( int )MathF.Round( moving.X / PixelsPerFrame );
        (Channel, AvfxCurveKey)? under = null;
        foreach( var c in shown ) {
            var (low, high) = ranges[c];
            var thick = c == focus || Picked.Count > 0 && Picked.Any( p => p.Channel == c ) ? 2.6f : 1.4f;
            Line( draw, SamplesOf( c, FirstFrame, size.X, PixelsPerFrame ), corner.X, FirstFrame, PixelsPerFrame, top, height, low, high, c.Color, thick );
            foreach( var key in c.Curve.Keys ) {
                var picked = Picked.Count > 0 && Picked.Contains( (c, key) );
                var at = new Vector2( X( key.Time.Value ), top + ( 1 - ( c.Value( key ) - low ) / ( high - low ) ) * height );
                if( picked && Doing == Drag.Keys ) at = new Vector2( X( key.Time.Value + moveFrames ), at.Y + moving.Y );
                if( hovered && Vector2.Distance( io.MousePos, at ) < 10 && ( under == null || c == focus ) ) under = (c, key);
                var r = ( picked ? 6.5f : 5f ) * ImGuiHelpers.GlobalScale;
                if( under is { } u && u.Item2 == key && !picked ) r += 1.5f;
                draw.AddRectFilled( at - new Vector2( r ), at + new Vector2( r ), picked ? 0xFFFFFFFF : c.Color );
                draw.AddRect( at - new Vector2( r ), at + new Vector2( r ), 0xFF000000 );
                if( key.Type.Value == KeyType.Step ) draw.AddLine( at + new Vector2( r + 1, 0 ), at + new Vector2( r + 5, 0 ), c.Color, 2 );
            }
        }
        var onHandle = Handles( file, draw, shown, X, FrameAt, Y, ranges, top, height, hovered );
        draw.PopClipRect();

        // Where the preview is
        if( Playback.Host is { } host ) {
            var x = X( host.Frame );
            draw.AddLine( new Vector2( x, corner.Y ), new Vector2( x, corner.Y + size.Y ), 0xFFE0C040, 1.5f );
            draw.AddText( new Vector2( x + 3, corner.Y + 1 ), 0xFFE0C040, Playback.Time( host.Frame ) );
        }

        // ===== The mouse =====
        if( hovered && io.MouseWheel != 0 ) {
            if( io.KeyCtrl && Shared ) ValueSpan *= MathF.Pow( 0.85f, io.MouseWheel );
            else {
                var frame = FrameAt( io.MousePos.X );
                PixelsPerFrame = Math.Clamp( PixelsPerFrame * MathF.Pow( 1.15f, io.MouseWheel ), 0.2f, 80 );
                FirstFrame = frame - ( io.MousePos.X - corner.X ) / PixelsPerFrame;
            }
        }
        if( hovered && ImGui.IsMouseClicked( ImGuiMouseButton.Middle ) ) (Doing, From) = (Drag.Pan, io.MousePos);
        if( hovered && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) && !onHandle ) {
            From = io.MousePos;
            if( io.MousePos.Y < top ) Doing = Drag.Ruler;
            else if( under is { } hit ) {
                if( !Picked.Contains( hit ) && !io.KeyShift && !io.KeyCtrl ) Picked.Clear();
                if( io.KeyCtrl && Picked.Contains( hit ) ) Picked.Remove( hit );
                else Picked.Add( hit );
                Doing = Drag.Keys;
            }
            else {
                // On a curve: that curve becomes the one worked on
                var frame = FrameAt( io.MousePos.X );
                var line = shown.Select( c => (c, d: MathF.Abs( Y( c, At( c, frame ) ) - io.MousePos.Y )) ).Where( x => x.d < 8 ).OrderBy( x => x.d ).Select( x => x.c ).FirstOrDefault();
                if( line != null ) { FocusKey = line.Key; if( !io.KeyShift ) Picked.Clear(); Doing = Drag.None; }
                else Doing = Drag.Box;
            }
        }
        if( hovered && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) && under == null && io.MousePos.Y >= top ) {
            // Adds a key on the nearest curve, where it is now
            var frame = ( int )MathF.Round( FrameAt( io.MousePos.X ) );
            var near = shown.Select( c => (c, d: MathF.Abs( Y( c, At( c, frame ) ) - io.MousePos.Y )) ).Where( x => x.d < 10 ).OrderBy( x => x.d ).Select( x => x.c ).FirstOrDefault();
            if( near != null ) AddKey( file, near, frame );
            Doing = Drag.None;
        }
        if( hovered && ImGui.IsMouseClicked( ImGuiMouseButton.Right ) && under is { } menu ) {
            if( !Picked.Contains( menu ) ) { Picked.Clear(); Picked.Add( menu ); }
            (Menu, MenuKey) = (menu.Item1, menu.Item2);
            ImGui.OpenPopup( "##key" );
        }
        switch( Doing ) {
            case Drag.Pan when ImGui.IsMouseDown( ImGuiMouseButton.Middle ):
                FirstFrame -= io.MouseDelta.X / PixelsPerFrame;
                if( Shared && shown.Count > 0 ) ValueMiddle += io.MouseDelta.Y * PerPixel( shown[0] );
                break;
            case Drag.Ruler when ImGui.IsMouseDown( ImGuiMouseButton.Left ):
                Playback.Host?.Seek( Math.Max( 0, ( int )MathF.Round( FrameAt( io.MousePos.X ) ) ) );
                break;
            case Drag.Box when ImGui.IsMouseDown( ImGuiMouseButton.Left ):
                draw.AddRectFilled( Vector2.Min( From, io.MousePos ), Vector2.Max( From, io.MousePos ), 0x30FFFFFF );
                draw.AddRect( Vector2.Min( From, io.MousePos ), Vector2.Max( From, io.MousePos ), 0x90FFFFFF );
                break;
            case Drag.Box: {
                var (a, b) = (Vector2.Min( From, io.MousePos ), Vector2.Max( From, io.MousePos ));
                if( !io.KeyShift ) Picked.Clear();
                if( Vector2.Distance( a, b ) > 3 ) foreach( var c in shown ) foreach( var key in c.Curve.Keys ) {
                    var at = new Vector2( X( key.Time.Value ), Y( c, c.Value( key ) ) );
                    if( at.X >= a.X && at.X <= b.X && at.Y >= a.Y && at.Y <= b.Y ) Picked.Add( (c, key) );
                }
                Doing = Drag.None;
                break;
            }
            case Drag.Keys when !ImGui.IsMouseDown( ImGuiMouseButton.Left ):
                if( moveFrames != 0 || MathF.Abs( moving.Y ) > 1 ) Move( file, moveFrames, moving.Y, PerPixel );
                Doing = Drag.None;
                break;
            case Drag.Keys:
                ImGui.SetTooltip( $"{( moveFrames >= 0 ? "+" : "" )}{moveFrames} 帧" + ( Picked.Count > 0 ? $"  {-moving.Y * PerPixel( Picked.First().Channel ):+0.###;-0.###}" : "" ) );
                break;
            case Drag.Pan or Drag.Ruler:
                Doing = Drag.None;
                break;
        }
        if( ImGui.IsWindowFocused() && !io.WantTextInput ) {
            if( ImGui.IsKeyPressed( ImGuiKey.Delete ) && Picked.Count > 0 ) Remove( file );
            if( ImGui.IsKeyPressed( ImGuiKey.F ) ) Fit( shown );
        }
        // Arrow keys nudge the picked keys
        if( ( hovered || ImGui.IsWindowFocused() ) && !io.WantTextInput && Picked.Count > 0 && Doing == Drag.None ) {
            var id = ImGui.GetID( "##canvas" );
            foreach( var k in new[] { ImGuiKey.LeftArrow, ImGuiKey.RightArrow, ImGuiKey.UpArrow, ImGuiKey.DownArrow } ) ImGuiP.SetKeyOwner( k, id );
            int frames = 0, steps = 0;
            if( ImGuiP.IsKeyPressed( ImGuiKey.LeftArrow, ImGuiInputFlags.Repeat, id ) ) frames--;
            if( ImGuiP.IsKeyPressed( ImGuiKey.RightArrow, ImGuiInputFlags.Repeat, id ) ) frames++;
            if( ImGuiP.IsKeyPressed( ImGuiKey.UpArrow, ImGuiInputFlags.Repeat, id ) ) steps++;
            if( ImGuiP.IsKeyPressed( ImGuiKey.DownArrow, ImGuiInputFlags.Repeat, id ) ) steps--;
            if( frames != 0 || steps != 0 ) {
                if( io.KeyShift ) frames *= 5;
                var share = io.KeyShift ? 0.1f : io.KeyAlt ? 0.001f : 0.01f; // of the curve's height
                Move( file, frames, -steps * share * height, PerPixel );
            }
        }
        if( ImGui.BeginPopup( "##key" ) ) {
            if( Menu != null && MenuKey != null ) Gui.TextDisabled( $"{Menu.Label} · {MenuKey.Time.Value}" );
            if( Gui.MenuItem( "直线¦Linear" ) ) SetType( file, KeyType.Linear );
            if( Gui.MenuItem( "平滑¦Spline" ) ) SetType( file, KeyType.Spline );
            if( Gui.MenuItem( "阶梯¦Step" ) ) SetType( file, KeyType.Step );
            ImGui.Separator();
            if( Gui.MenuItem( "删除¦Delete", "Delete" ) ) Remove( file );
            ImGui.EndPopup();
        }
    }

    // ===== Bezier handles =====

    private (Channel Channel, AvfxCurveKey Key, bool Right, Vector3 Before)? Handle;

    /// <summary>
    /// A picked smooth key shows where the curve leaves and enters it; dragging a handle's end bends the curve, as in
    /// Spine. The game keeps one slope a key, so both handles turn together. True while the mouse is on or holding one.
    /// </summary>
    private bool Handles( AvfxFile file, ImDrawListPtr draw, List<Channel> shown, Func<float, float> X, Func<float, float> frameAt, Func<Channel, float, float> Y,
        Dictionary<Channel, (float Low, float High)> ranges, float top, float height, bool hovered ) {
        var io = ImGui.GetIO();
        if( Handle is { } held ) {
            var (c, key, right, before) = held;
            var keys = c.Curve.Keys;
            var i = keys.IndexOf( key );
            if( i < 0 ) { Handle = null; return false; }
            var (low, high) = ranges[c];
            var value = low + ( 1 - ( io.MousePos.Y - top ) / height ) * ( high - low );
            var away = frameAt( io.MousePos.X ) - key.Time.Value;
            away = right ? MathF.Max( 0.2f, away ) : MathF.Min( -0.2f, away );
            key.Data.Value = CurveShapes.WithSlope( keys, i, ( value - key.Data.Value.Z ) / away );
            Gui.SetTooltip( $"{Gui.T( "斜率¦Slope" )} {c.Shown( CurveShapes.Slope( keys, i ) ):0.####}{c.Unit}/{Gui.T( "帧¦frame" )}" );
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) {
                Handle = null;
                var after = key.Data.Value;
                if( after != before ) {
                    file.Command.AddAndExecute( new ParsedSimpleCommand<Vector3>( key.Data, before, after ) );
                    selection.Touch();
                }
            }
        }
        if( Picked.Count > 60 ) return Handle != null;
        var over = false;
        foreach( var (c, key) in Picked ) {
            if( c.Curve.IsColor || !shown.Contains( c ) ) continue;
            var keys = c.Curve.Keys;
            var i = keys.IndexOf( key );
            if( i < 0 ) continue;
            var slope = CurveShapes.Slope( keys, i );
            var at = new Vector2( X( key.Time.Value ), Y( c, key.Data.Value.Z ) );
            foreach( var side in new[] { -1, 1 } ) {
                // The way to a key is its type: the handle after it belongs to the next key's type
                if( i + side < 0 || i + side >= keys.Count || keys[side > 0 ? i + 1 : i].Type.Value != KeyType.Spline ) continue;
                var reach = ( keys[i + side].Time.Value - key.Time.Value ) / 3f;
                var end = new Vector2( X( key.Time.Value + reach ), Y( c, key.Data.Value.Z + slope * reach ) );
                // Short handles are drawn at least 30 pixels long, in the same direction
                if( Vector2.Distance( at, end ) < 30 ) end = at + Vector2.Normalize( end - at + new Vector2( 1e-4f, 0 ) ) * 30;
                draw.AddLine( at, end, 0xB0FFFFFF, 1.2f );
                var near = hovered && Vector2.Distance( end, io.MousePos ) < 11;
                over |= near;
                draw.AddCircleFilled( end, ( near ? 7.5f : 6f ) * ImGuiHelpers.GlobalScale, near ? 0xFFFFFFFF : 0xFF9CD4FF );
                draw.AddCircle( end, ( near ? 7.5f : 6f ) * ImGuiHelpers.GlobalScale, 0xFF000000 );
                if( near && Handle == null && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) ) Handle = (c, key, side > 0, key.Data.Value);
            }
        }
        return over || Handle != null;
    }

    // ===== Exact values =====

    /// <summary>Keys being changed by a field, as they were: put back and written as one change when the field lets go.</summary>
    private Dictionary<AvfxCurveKey, (int Time, Vector3 Data)>? Live;

    private void BeginLive() => Live ??= Picked.Select( p => p.Key ).Distinct().ToDictionary( k => k, k => (k.Time.Value, k.Data.Value) );

    private void EndLive( AvfxFile file ) {
        if( Live == null ) return;
        var now = Live.Keys.ToDictionary( k => k, k => (k.Time.Value, k.Data.Value) );
        foreach( var (key, (time, data)) in Live ) (key.Time.Value, key.Data.Value) = (time, data);
        Live = null;
        if( now.All( n => n.Value == ( n.Key.Time.Value, n.Key.Data.Value ) ) ) return;
        var changes = new Dictionary<AvfxCurveData, List<(KeyType, int, Vector3)>>();
        var pick = new List<(Channel, int, float)>();
        foreach( var group in Picked.GroupBy( p => p.Channel.Curve ) ) {
            changes[group.Key] = [.. group.Key.Keys.Select( k => now.TryGetValue( k, out var n ) ? (k.Type.Value, Math.Max( 0, n.Item1 ), n.Item2) : (k.Type.Value, ( int )k.Time.Value, k.Data.Value) )];
            foreach( var (c, k) in group ) if( now.TryGetValue( k, out var n ) ) pick.Add( (c, Math.Max( 0, n.Item1 ), n.Item2[c.Part]) );
        }
        Commit( file, changes, pick );
    }

    /// <summary>
    /// The first picked key's frame, value, type and slope to drag or type exactly. With several picked, a change moves
    /// them all by as much.
    /// </summary>
    private void Inspector( AvfxFile file ) {
        if( Picked.Count == 0 ) { if( Live != null ) EndLive( file ); return; }
        var (c, key) = Live != null ? Picked.First( p => Live.ContainsKey( p.Key ) ) : Picked.OrderBy( p => p.Key.Time.Value ).First();
        var scale = ImGuiHelpers.GlobalScale;
        var many = Picked.Count > 1;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored( ImGui.ColorConvertU32ToFloat4( c.Color ), c.Label );
        ImGui.SameLine();
        var active = false;

        var frame = key.Time.Value;
        ImGui.SetNextItemWidth( 90 * scale );
        if( ImGui.DragInt( Gui.Label( many ? "帧（全部平移）¦Frame (all move)" : "帧¦Frame" ), ref frame, 0.2f ) ) {
            BeginLive();
            var by = frame - Live![key].Time;
            foreach( var (k, (time, _)) in Live ) k.Time.Value = time + by;
        }
        active |= ImGui.IsItemActive();
        ImGui.SameLine();

        var value = c.Shown( c.Value( key ) );
        ImGui.SetNextItemWidth( 120 * scale );
        var speed = MathF.Max( 0.0005f, MathF.Abs( value ) * 0.005f ) * ( ImGui.GetIO().KeyAlt ? 0.1f : 1 );
        if( ImGui.DragFloat( Gui.Label( ( many ? "数值（全部加减）¦Value (all add)" : "数值¦Value" ) + c.Unit ), ref value, speed, 0, 0, "%.4f" ) ) {
            BeginLive();
            var by = c.Raw( value ) - Live![key].Data[c.Part];
            // The same amount on each picked key, on its own part (red, green or blue of a colour)
            foreach( var (pc, pk) in Picked ) {
                var now = pk.Data.Value;
                now[pc.Part] = Live[pk].Data[pc.Part] + by;
                pk.Data.Value = now;
            }
        }
        active |= ImGui.IsItemActive();
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "拖动改数值（按住 Alt 更细），双击直接输入¦Drag to change (Alt is finer); double click to type" );

        if( !c.Curve.IsColor && key.Type.Value == KeyType.Spline || !c.Curve.IsColor && c.Curve.Keys.IndexOf( key ) is var i && i + 1 < c.Curve.Keys.Count && c.Curve.Keys[i + 1].Type.Value == KeyType.Spline ) {
            ImGui.SameLine();
            var keys = c.Curve.Keys;
            var at = keys.IndexOf( key );
            var slope = c.Shown( CurveShapes.Slope( keys, at ) );
            ImGui.SetNextItemWidth( 100 * scale );
            if( ImGui.DragFloat( Gui.Label( $"斜率（{c.Unit}/帧）¦Slope ({c.Unit}/frame)" ), ref slope, MathF.Max( 0.0005f, MathF.Abs( slope ) * 0.01f ), 0, 0, "%.4f" ) ) {
                BeginLive();
                foreach( var (pc, pk) in Picked.Where( p => !p.Channel.Curve.IsColor ) ) pk.Data.Value = CurveShapes.WithSlope( pc.Curve.Keys, pc.Curve.Keys.IndexOf( pk ), pc.Raw( slope ) );
            }
            active |= ImGui.IsItemActive();
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "曲线经过这个关键帧时的倾斜程度；0 为水平（缓入缓出）¦How steep the curve is through the key; 0 is level (eases)" );
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth( 90 * scale );
        var names = new[] { "平滑¦Smooth", "直线¦Linear", "阶梯¦Step" };
        if( Gui.BeginCombo( "##type", names[( int )key.Type.Value] ) ) {
            for( var t = 0; t < 3; t++ ) if( Gui.Selectable( names[t], t == ( int )key.Type.Value ) ) SetType( file, ( KeyType )t );
            ImGui.EndCombo();
        }
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "从上一个关键帧到这个关键帧的过渡方式¦How the curve comes to this key from the one before" );
        if( !active && Live != null ) EndLive( file );
    }

    // ===== Shapes =====

    private static readonly Orbit Circle = new();
    private static Wave Form;
    private static int WaveAxis, WaveFrames = 60;
    private static float WaveMiddle, WaveHeight = 1, WavePhase, WaveLimit = 5;

    /// <summary>The picked keys, or every key of the curves shown when none are.</summary>
    private List<(Channel Channel, AvfxCurveKey Key)> Chosen( List<Channel> shown ) =>
        Picked.Count > 0 ? [.. Picked] : [.. shown.SelectMany( c => c.Curve.Keys.Select( k => (c, k) ) )];

    private void Run( AvfxFile file, List<ICommand> commands ) {
        if( commands.Count == 0 ) return;
        var keep = Picked.ToList();
        file.Command.AddAndExecute( new CompoundCommand( commands ) );
        selection.Touch();
        Picked.Clear();
        foreach( var p in keep ) if( p.Channel.Curve.Keys.Contains( p.Key ) ) Picked.Add( p );
    }

    /// <summary>Buttons as in Spine's graph: how the curve moves between keys, turned round, repeated, or made from a wave or a circle.</summary>
    private void Shapes( AvfxFile file, List<Channel> shown ) {
        var target = Picked.Count > 0 ? $"选中的 {Picked.Count} 个关键帧¦the {Picked.Count} picked keys" : "显示的所有曲线¦every curve shown";
        Gui.TextDisabled( "形状¦Shape" );
        ImGui.SameLine();
        foreach( var (name, help, action) in new (string, string, Action)[] {
            ("平滑¦Smooth", "贝塞尔曲线：平滑经过关键帧，可拖动手柄改弧度¦Bezier: smooth through the keys; drag the handles to bend", () => Shape( file, shown, KeyType.Spline, 1, 1 )),
            ("缓入缓出¦Ease in-out", "在每个关键帧处慢下来（斜率为 0）¦Slows down at every key (level there)", () => Shape( file, shown, KeyType.Spline, 0, 0 )),
            ("缓入¦Ease in", "开头慢，后面快¦Slow at the start", () => Shape( file, shown, KeyType.Spline, 0, 1 )),
            ("缓出¦Ease out", "开头快，结尾慢¦Slow at the end", () => Shape( file, shown, KeyType.Spline, 1, 0 )),
            ("直线¦Linear", "匀速变化¦At an even pace", () => Shape( file, shown, KeyType.Linear, null, null )),
            ("阶梯¦Stepped", "保持不变，到下一个关键帧才跳变¦Holds, then jumps at the next key", () => Shape( file, shown, KeyType.Step, null, null )),
            ("左右翻转¦Reverse", "时间倒过来¦Plays backwards", () => Flip( file, shown, true )),
            ("上下翻转¦Invert", "以中间为轴翻转数值¦Turns the values upside down", () => Flip( file, shown, false )),
            ("循环¦Loop", "播完最后一个关键帧后从头重复（再点一次取消）¦Repeats after the last key (again to stop)", () => Loop( file, shown )),
        } ) {
            if( Gui.SmallButton( name ) ) action();
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( $"{Gui.T( help )}\n{Gui.T( "作用于：¦On: " )}{Gui.T( target )}" );
            ImGui.SameLine();
        }
        var scalar = shown.Where( c => !c.Curve.IsColor ).GroupBy( c => c.Curve ).Select( g => g.First() ).ToList();
        ImGui.BeginDisabled( scalar.Count == 0 );
        if( Gui.SmallButton( "波形…¦Wave…" ) ) {
            var first = Picked.Select( p => p.Channel ).FirstOrDefault( c => !c.Curve.IsColor );
            WaveAxis = Math.Max( 0, first == null ? 0 : scalar.FindIndex( c => c.Curve == first.Curve ) );
            WaveMiddle = CurveShapes.Middle( scalar[WaveAxis].Curve );
            ImGui.OpenPopup( "##wave" );
        }
        ImGui.EndDisabled();
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "用正弦、三角、方波等替换一条曲线¦Replaces a curve with a sine, triangle, square… wave" );
        var group = ( Picked.Select( p => p.Channel ).FirstOrDefault() ?? shown.FirstOrDefault() )?.Group as AvfxCurve3Axis;
        ImGui.SameLine();
        ImGui.BeginDisabled( group == null );
        if( Gui.SmallButton( "圆周运动…¦Circle…" ) ) ImGui.OpenPopup( "##circle" );
        ImGui.EndDisabled();
        if( ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenDisabled ) ) Gui.SetTooltip( group == null ? "先选一条位置、旋转等 XYZ 曲线上的关键帧¦Pick a key of an XYZ curve such as position first" : $"把 {UiText.Text( group.Name )} 的 XYZ 换成绕圈运动¦Makes {UiText.Text( group.Name )} XYZ go round a circle" );
        if( ImGui.BeginPopup( "##wave" ) ) {
            if( WaveAxis < scalar.Count && ShapePanel.DrawWave( ref Form, [.. scalar.Select( c => $"{EffectSelection.NameOf( c.Node )} · {c.Label}" )], ref WaveAxis, ref WaveMiddle, ref WaveHeight, ref WaveFrames, ref WavePhase, ref WaveLimit ) ) {
                Run( file, CurveShapes.Apply( Form, scalar[WaveAxis].Curve, WaveMiddle, WaveHeight, WaveFrames, WavePhase, WaveLimit ) );
                Picked.Clear();
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        if( ImGui.BeginPopup( "##circle" ) ) {
            if( group != null && ShapePanel.DrawOrbit( Circle, () => new Vector3( CurveShapes.Middle( group.X ), CurveShapes.Middle( group.Y ), CurveShapes.Middle( group.Z ) ) ) ) {
                Run( file, CurveShapes.Apply( Circle, group.X, group.Y, group.Z, group.AxisConnectType ) );
                Picked.Clear();
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        ImGui.NewLine();
    }

    /// <summary>
    /// The way between keys. A smooth key's weights set its slope: 1 and 1 follow the keys around it, 0 is level there.
    /// For an ease in, the first key of each curve is level and the rest follow; an ease out the other way round.
    /// </summary>
    private void Shape( AvfxFile file, List<Channel> shown, KeyType type, float? first, float? rest ) {
        var commands = new List<ICommand>();
        foreach( var group in Chosen( shown ).GroupBy( c => c.Channel.Curve ) ) {
            var curve = group.Key;
            var keys = group.Select( g => g.Key ).Distinct().OrderBy( k => k.Time.Value ).ToList();
            for( var n = 0; n < keys.Count; n++ ) {
                var key = keys[n];
                var i = curve.Keys.IndexOf( key );
                // A key's type is the way to it; the way from a picked key goes with it when the next one is picked too
                if( i > 0 || keys.Count == 1 ) commands.Add( new ParsedSimpleCommand<KeyType>( key.Type, type ) );
                if( keys.Count == 1 && i + 1 < curve.Keys.Count ) commands.Add( new ParsedSimpleCommand<KeyType>( curve.Keys[i + 1].Type, type ) );
                if( type != KeyType.Spline || curve.IsColor ) continue;
                // Ease in: level at the start of the run; ease out: level at its end
                var weight = first == rest ? first!.Value : first == 0 ? ( n == 0 ? 0 : 1 ) : ( n == keys.Count - 1 ? 0 : 1 );
                commands.Add( new ParsedSimpleCommand<Vector3>( key.Data, key.Data.Value with { X = weight, Y = weight } ) );
            }
        }
        Run( file, commands );
    }

    private void Flip( AvfxFile file, List<Channel> shown, bool time ) {
        var commands = new List<ICommand>();
        foreach( var group in Chosen( shown ).GroupBy( c => c.Channel.Curve ) ) {
            var curve = group.Key;
            var keys = group.Select( g => g.Key ).Distinct().OrderBy( k => k.Time.Value ).ToList();
            if( keys.Count < 2 && time ) continue;
            if( time ) {
                int start = keys[0].Time.Value, end = keys[^1].Time.Value;
                var types = keys.Select( k => k.Type.Value ).ToList();
                for( var i = 0; i < keys.Count; i++ ) {
                    commands.Add( new ParsedSimpleCommand<int>( keys[i].Time, start + end - keys[i].Time.Value ) );
                    commands.Add( new ParsedSimpleCommand<KeyType>( keys[i].Type, types[Math.Min( i + 1, keys.Count - 1 )] ) ); // the way to a key was the way from it
                    if( !curve.IsColor ) commands.Add( new ParsedSimpleCommand<Vector3>( keys[i].Data, keys[i].Data.Value with { X = keys[i].Data.Value.Y, Y = keys[i].Data.Value.X } ) );
                }
                curve.Sort( commands );
            }
            else {
                // Colour curves flip each of red, green and blue shown
                var parts = group.Select( g => g.Channel.Part ).Distinct().ToList();
                foreach( var part in parts ) {
                    var sum = keys.Min( k => k.Data.Value[part] ) + keys.Max( k => k.Data.Value[part] );
                    foreach( var key in keys ) {
                        var data = key.Data.Value;
                        data[part] = sum - data[part];
                        commands.Add( new ParsedSimpleCommand<Vector3>( key.Data, data ) );
                    }
                }
            }
        }
        Run( file, commands );
    }

    private void Loop( AvfxFile file, List<Channel> shown ) {
        var curves = Chosen( shown ).Select( c => c.Channel.Curve ).Distinct().ToList();
        var looped = curves.All( CurveShapes.Loops );
        var commands = new List<ICommand>();
        foreach( var curve in curves ) {
            if( !curve.PostBehavior.IsAssigned() ) commands.Add( new VfxEditor.Formats.AvfxFormat.Assign.AvfxAssignCommand( curve.PostBehavior, true ) );
            commands.Add( new ParsedSimpleCommand<CurveBehavior>( curve.PostBehavior.Parsed, looped ? CurveBehavior.Const : CurveBehavior.Repeat ) );
        }
        Run( file, commands );
        selection.Say( looped ? "已取消循环¦No longer loops" : "播完后从头重复¦Repeats after its last key" );
    }

    // ===== Changes =====

    private static List<(KeyType Type, int Time, Vector3 Data)> KeysOf( AvfxCurveData curve ) => curve.Keys.Select( k => (k.Type.Value, ( int )k.Time.Value, k.Data.Value) ).ToList();

    private void Commit( AvfxFile file, Dictionary<AvfxCurveData, List<(KeyType Type, int Time, Vector3 Data)>> changes, List<(Channel Channel, int Time, float Value)> pick ) {
        if( changes.Count == 0 ) return;
        EffectBatch.SetKeys( file, changes.Select( c => (c.Key, c.Value) ) );
        selection.Touch();
        Picked.Clear();
        foreach( var (channel, time, value) in pick ) if( channel.Curve.Keys.FirstOrDefault( k => k.Time.Value == time && MathF.Abs( channel.Value( k ) - value ) < 1e-4f ) is { } key ) Picked.Add( (channel, key) );
    }

    private void Move( AvfxFile file, int frames, float pixelsDown, Func<Channel, float> perPixel ) {
        var changes = new Dictionary<AvfxCurveData, List<(KeyType, int, Vector3)>>();
        var pick = new List<(Channel, int, float)>();
        foreach( var group in Picked.GroupBy( p => p.Channel.Curve ) ) {
            var curve = group.Key;
            var keys = curve.Keys.ToList();
            var next = KeysOf( curve );
            foreach( var (channel, key) in group ) {
                var i = keys.IndexOf( key );
                if( i < 0 ) continue;
                var (type, time, data) = next[i];
                data[channel.Part] -= pixelsDown * perPixel( channel );
                next[i] = (type, Math.Max( 0, time + frames ), data);
                pick.Add( (channel, next[i].Item2, data[channel.Part]) );
            }
            changes[curve] = next;
        }
        Commit( file, changes, pick );
    }

    private void AddKey( AvfxFile file, Channel channel, int frame ) {
        if( channel.Curve.Keys.Any( k => k.Time.Value == frame ) ) return;
        var keys = KeysOf( channel.Curve );
        var data = channel.Curve.IsColor ? new Vector3( At( channel with { Part = 0 }, frame ), At( channel with { Part = 1 }, frame ), At( channel with { Part = 2 }, frame ) ) : new Vector3( 1, 1, At( channel, frame ) );
        var type = channel.Curve.Keys.LastOrDefault( k => k.Time.Value < frame )?.Type.Value ?? KeyType.Linear;
        keys.Add( (type, frame, data) );
        Commit( file, new() { [channel.Curve] = keys }, [(channel, frame, data[channel.Part])] );
    }

    private void SetType( AvfxFile file, KeyType type ) {
        var changes = new Dictionary<AvfxCurveData, List<(KeyType, int, Vector3)>>();
        var pick = new List<(Channel, int, float)>();
        foreach( var group in Picked.GroupBy( p => p.Channel.Curve ) ) {
            var keys = group.Key.Keys.ToList();
            var next = KeysOf( group.Key );
            foreach( var (channel, key) in group ) if( keys.IndexOf( key ) is var i and >= 0 ) {
                next[i] = (type, next[i].Item2, next[i].Item3);
                pick.Add( (channel, next[i].Item2, next[i].Item3[channel.Part]) );
            }
            changes[group.Key] = next;
        }
        Commit( file, changes, pick );
    }

    private void Remove( AvfxFile file ) {
        var changes = new Dictionary<AvfxCurveData, List<(KeyType, int, Vector3)>>();
        foreach( var group in Picked.GroupBy( p => p.Channel.Curve ) ) {
            var gone = group.Select( p => p.Key ).ToHashSet();
            var left = group.Key.Keys.Where( k => !gone.Contains( k ) ).Select( k => (k.Type.Value, ( int )k.Time.Value, k.Data.Value) ).ToList();
            if( left.Count == 0 ) { selection.Say( "曲线至少要留一个关键帧¦A curve keeps at least one key" ); continue; }
            changes[group.Key] = left;
        }
        Commit( file, changes, [] );
    }
}
