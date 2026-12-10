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
    private sealed record Channel( AvfxNode Node, string Label, AvfxCurveData Curve, int Part, uint Color ) {
        public float Value( AvfxCurveKey key ) => key.Data.Value[Part];
        public string Key => $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode( Curve )}:{Part}";
    }

    private readonly HashSet<string> Hidden = [];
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

    private static IEnumerable<AvfxItem> Curves( AvfxNode node ) => node switch {
        AvfxParticle p => p.AnimationSplitDisplay.Items,
        AvfxEmitter e => e.AnimationSplitDisplay.Items,
        _ => [],
    };

    private static List<Channel> ChannelsOf( AvfxNode node ) {
        var list = new List<Channel>();
        var colour = 0;
        void Add( string label, AvfxCurveData curve ) {
            if( !CurveEval.Has( curve ) ) return;
            if( curve.IsColor ) for( var i = 0; i < 3; i++ ) list.Add( new( node, $"{label} {"RGB"[i]}", curve, i, Axes[i] ) );
            else {
                var axis = curve.Name.Replace( "R", "" ) is { Length: 1 } a && "XYZ".Contains( a[0] ) ? "XYZ".IndexOf( a[0] ) : -1;
                list.Add( new( node, label, curve, 2, axis >= 0 ? Axes[axis] : Palette[colour++ % Palette.Length] ) );
            }
        }
        foreach( var item in Curves( node ) ) {
            if( item is AvfxCurveData data ) Add( UiText.Text( data.Name ), data );
            else if( item is AvfxCurveBase group ) foreach( var part in EffectBatch.Children( group ).OfType<AvfxCurveData>() ) Add( $"{UiText.Text( group.Name )} {UiText.Text( part.Name )}", part );
        }
        return list;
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

    // ===== Drawing =====

    public void Draw() {
        if( selection.File is not { } file ) { Gui.TextDisabled( "先打开一个特效¦Open an effect first" ); return; }
        if( System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode( file ) != LastFile ) {
            (LastFile, PixelsPerFrame) = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode( file ), 0);
            Picked.Clear();
        }
        var nodes = ( ShowAll || selection.Nodes.Count == 0 ? EffectBatch.All( file ) : selection.Nodes ).Where( n => n is AvfxParticle or AvfxEmitter ).Distinct().ToList();
        // Every line its own colour, far round the colour wheel from the one before it
        var count = 0;
        var groups = nodes.Select( n => (Node: n, Channels: ChannelsOf( n )) ).Where( g => g.Channels.Count > 0 ).ToList()
            .Select( g => (g.Node, Channels: g.Channels.Select( c => c with { Color = Hue( count++ ) } ).ToList()) ).ToList();
        var all = groups.SelectMany( g => g.Channels ).ToList();
        var shown = all.Where( c => !Hidden.Contains( c.Key ) ).ToList();
        Picked.RemoveWhere( p => !shown.Contains( p.Channel ) || !p.Channel.Curve.Keys.Contains( p.Key ) );

        Toolbar( file, shown );
        var scale = ImGuiHelpers.GlobalScale;
        var tree = 230 * scale;
        ImGui.BeginChild( "##channels", new Vector2( tree, 0 ), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeX );
        Tree( groups );
        ImGui.EndChild();
        ImGui.SameLine();
        ImGui.BeginChild( "##graph", Vector2.Zero, ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse );
        Graph( file, shown );
        ImGui.EndChild();
    }

    private void Toolbar( AvfxFile file, List<Channel> shown ) {
        Playback.DrawBar();
        ImGui.SameLine();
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
        foreach( var (type, icon, label) in new[] { (KeyType.Linear, FontAwesomeIcon.Slash, "直线¦Linear"), (KeyType.Spline, FontAwesomeIcon.BezierCurve, "平滑¦Spline"), (KeyType.Step, FontAwesomeIcon.ChartBar, "阶梯¦Step") } ) {
            if( Gui.Tool( icon, $"选中的关键帧改为{label}" ) ) SetType( file, type );
            ImGui.SameLine();
        }
        if( Gui.Tool( FontAwesomeIcon.Trash, "删除选中的关键帧（Delete）¦Delete the picked keys (Delete)" ) ) Remove( file );
        ImGui.EndDisabled();
        ImGui.SameLine();
        Gui.TextDisabled( Picked.Count > 0 ? $"已选 {Picked.Count} 个关键帧¦{Picked.Count} keys picked" : "双击曲线加关键帧，拖动改时间和数值¦Double click a curve to add a key; drag keys in time and value" );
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
                    if( ImGui.Selectable( c.Label, Picked.Any( p => p.Channel == c ), ImGuiSelectableFlags.AllowDoubleClick ) && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) ) {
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
        var size = ImGui.GetContentRegionAvail();
        var last = Math.Max( 10, shown.Count == 0 ? 30 : shown.Max( c => c.Curve.Keys[^1].Time.Value ) );
        FirstFrame = -2;
        PixelsPerFrame = MathF.Max( 0.5f, ( MathF.Max( 300, size.X - 250 * ImGuiHelpers.GlobalScale ) ) / ( last + 4 ) );
        var values = shown.SelectMany( c => c.Curve.Keys.Select( c.Value ) ).ToList();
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
        var top = corner.Y + ruler;
        var height = size.Y - ruler;

        float X( float frame ) => corner.X + ( frame - FirstFrame ) * PixelsPerFrame;
        float FrameAt( float x ) => FirstFrame + ( x - corner.X ) / PixelsPerFrame;
        // Each curve's own range, or the shared one
        var ranges = new Dictionary<Channel, (float Low, float High)>();
        foreach( var c in shown ) {
            if( Shared ) { ranges[c] = (ValueMiddle - ValueSpan / 2, ValueMiddle + ValueSpan / 2); continue; }
            var v = c.Curve.Keys.Select( c.Value ).ToList();
            float low = v.Min(), high = v.Max();
            if( high - low < 1e-5f ) (low, high) = (low - 1, high + 1);
            var pad = ( high - low ) * 0.1f;
            ranges[c] = (low - pad, high + pad);
        }
        float Y( Channel c, float v ) { var (low, high) = ranges[c]; return top + ( 1 - ( v - low ) / ( high - low ) ) * height; }
        float PerPixel( Channel c ) { var (low, high) = ranges[c]; return ( high - low ) / height; }

        // Background, frame grid and ruler
        draw.AddRectFilled( corner, corner + size, 0xFF262626 );
        draw.AddRectFilled( corner, new Vector2( corner.X + size.X, top ), 0xFF1C1C1C );
        var step = new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500 }.First( s => s * PixelsPerFrame >= 40 );
        for( var f = ( int )MathF.Floor( FirstFrame / step ) * step; X( f ) < corner.X + size.X; f += step ) {
            if( X( f ) < corner.X ) continue;
            draw.AddLine( new Vector2( X( f ), top ), new Vector2( X( f ), corner.Y + size.Y ), f == 0 ? 0xFF606060 : 0xFF333333 );
            draw.AddText( new Vector2( X( f ) + 2, corner.Y + 1 ), 0xFFAAAAAA, $"{f}" );
        }
        if( Shared ) foreach( var c in shown.Take( 1 ) ) draw.AddLine( new Vector2( corner.X, Y( c, 0 ) ), new Vector2( corner.X + size.X, Y( c, 0 ) ), 0xFF505050 );
        // A diamond on the ruler for every frame that has a key
        foreach( var time in shown.SelectMany( c => c.Curve.Keys.Select( k => k.Time.Value ) ).Distinct() ) {
            var at = new Vector2( X( time ), top - 5 );
            draw.AddQuadFilled( at + new Vector2( 0, -4 ), at + new Vector2( 4, 0 ), at + new Vector2( 0, 4 ), at + new Vector2( -4, 0 ), 0xFF3080F0 );
        }

        // The curves, sampled per pixel, and their keys
        draw.PushClipRect( new Vector2( corner.X, top ), corner + size, true );
        var moving = Doing == Drag.Keys ? ImGui.GetMousePos() - From : Vector2.Zero;
        var moveFrames = ( int )MathF.Round( moving.X / PixelsPerFrame );
        (Channel, AvfxCurveKey)? under = null;
        foreach( var c in shown ) {
            var points = new List<Vector2>();
            for( var x = 0f; x <= size.X; x += 2 ) points.Add( new Vector2( corner.X + x, Y( c, At( c, FrameAt( corner.X + x ) ) ) ) );
            var thick = Picked.Any( p => p.Channel == c ) ? 2.2f : 1.4f;
            for( var i = 1; i < points.Count; i++ ) draw.AddLine( points[i - 1], points[i], c.Color, thick );
            foreach( var key in c.Curve.Keys ) {
                var picked = Picked.Contains( (c, key) );
                var at = new Vector2( X( key.Time.Value ), Y( c, c.Value( key ) ) );
                if( picked && Doing == Drag.Keys ) at = new Vector2( X( key.Time.Value + moveFrames ), at.Y + moving.Y );
                if( hovered && Vector2.Distance( io.MousePos, at ) < 6 ) under = (c, key);
                var r = picked ? 4.5f : 3.5f;
                draw.AddRectFilled( at - new Vector2( r ), at + new Vector2( r ), picked ? 0xFFFFFFFF : c.Color );
                draw.AddRect( at - new Vector2( r ), at + new Vector2( r ), 0xFF000000 );
                if( key.Type.Value == KeyType.Step ) draw.AddLine( at + new Vector2( r + 1, 0 ), at + new Vector2( r + 5, 0 ), c.Color, 2 );
            }
        }
        draw.PopClipRect();

        // Where the preview is
        if( Playback.Host is { } host ) {
            var x = X( host.Frame );
            draw.AddLine( new Vector2( x, corner.Y ), new Vector2( x, corner.Y + size.Y ), 0xFFE0C040, 1.5f );
            draw.AddText( new Vector2( x + 3, corner.Y + 1 ), 0xFFE0C040, $"{host.Frame}" );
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
        if( hovered && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) ) {
            From = io.MousePos;
            if( io.MousePos.Y < top ) Doing = Drag.Ruler;
            else if( under is { } hit ) {
                if( !Picked.Contains( hit ) && !io.KeyShift && !io.KeyCtrl ) Picked.Clear();
                if( io.KeyCtrl && Picked.Contains( hit ) ) Picked.Remove( hit );
                else Picked.Add( hit );
                Doing = Drag.Keys;
            }
            else Doing = Drag.Box;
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
