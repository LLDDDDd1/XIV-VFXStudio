using System.Numerics;
using System.Text.Json.Nodes;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command;
using VfxEditor.Formats.TextureFormat.Textures;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>The effect as a node graph: drag nodes, pull links, add and cut. The selected node's settings are on the right.</summary>
internal sealed unsafe class NodeGraphWindow( EffectSelection selection ) {
    public const string Title = "节点图¦Node graph###NodeGraph";

    private sealed class Box {
        public AvfxNode Node = null!;
        public Vector2 Position, Size;
        public List<EffectLinks.Slot> Slots = [];
        public Vector2 Input => Position + new Vector2( 0, Header / 2 );
        public Vector2 Output( int slot ) => Position + new Vector2( Size.X, Header + Row * ( slot + 0.5f ) );
    }

    private const float Width = 190, Header = 26, Row = 20, Picture = 64;
    private const uint Orange = 0xFF2C9CFF, White = 0xFFFFFFFF, Grey = 0xFFA0A0A0;
    private static readonly (string Kind, string Label)[] Kinds = [("particle", "粒子¦Particle"), ("emitter", "发射器¦Emitter"), ("timeline", "时间轴¦Timeline"), ("texture", "贴图¦Texture"), ("model", "模型¦Model"), ("binder", "绑定点¦Binder"), ("effector", "效果器¦Effector")];

    public bool IsOpen;
    private AvfxFile? File;
    private Dictionary<AvfxNode, Vector2> Places = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<AvfxFile, Dictionary<AvfxNode, Vector2>> Layouts = [];

    private Dictionary<AvfxNode, Vector2> PlacesOf( AvfxFile file ) => Layouts.GetValue( file, _ => [] );

    /// <summary>Positions in the order the file lists its nodes, for projects.</summary>
    public JsonNode? Save( AvfxFile file ) {
        var places = PlacesOf( file );
        return places.Count == 0 ? null : new JsonArray( [.. EffectBatch.All( file ).Select( n => places.TryGetValue( n, out var p ) ? ( JsonNode )new JsonArray( MathF.Round( p.X ), MathF.Round( p.Y ) ) : null )] );
    }

    public void Load( AvfxFile file, JsonNode layout ) {
        var places = PlacesOf( file );
        places.Clear();
        foreach( var (node, at) in EffectBatch.All( file ).Zip( layout.AsArray() ) ) if( at is JsonArray { Count: 2 } ) places[node] = new Vector2( at[0]!.GetValue<float>(), at[1]!.GetValue<float>() );
    }
    private readonly List<Box> Boxes = [];
    private Vector2 Pan = new( 40, 40), Corner, Area;
    private float Zoom = 1;
    private bool Fit;

    private (AvfxNode Node, string Slot)? Pulling;
    private (AvfxNode? From, string? Slot, Vector2 At) Adding;
    private readonly SelectionMenu Menu = new( selection );
    private bool OpenAdd; // the menu belongs to the graph, the button does not
    private Vector2? BoxFrom, CutFrom;
    private bool Dragging, Grabbing;
    private Dictionary<AvfxNode, Vector2> GrabStart = [];

    private Vector2 ToScreen( Vector2 p ) => Corner + ( p + Pan ) * Zoom;
    private Vector2 ToGraph( Vector2 p ) => ( p - Corner ) / Zoom - Pan;

    public void Draw() {
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 1280, 760 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse ) ) {
            if( selection.File is { } file ) DrawBody( file );
            else Gui.TextDisabled( "先打开或新建一个特效¦Open or create an effect first" );
        }
        ImGui.End();
    }

    private void DrawBody( AvfxFile file ) {
        if( file != File ) {
            File = file;
            Places = PlacesOf( file );
            Fit = true;
        }
        var links = new EffectLinks( file );
        if( Gui.Button( "添加¦Add (Shift+A)" ) ) { Adding = (null, null, ToGraph( Corner + Area / 2 )); OpenAdd = true; }
        ImGui.SameLine();
        if( Gui.Button( "整理¦Arrange" ) ) { Places.Clear(); Fit = true; }
        ImGui.SameLine();
        if( Gui.Button( "显示全部¦Fit (Home)" ) ) Fit = true;
        ImGui.SameLine();
        Gui.TextDisabled( selection.Note.Length > 0 ? selection.Note : "从右侧圆点拉线；Ctrl+右键拖动剪断；中键平移，滚轮缩放¦Drag from the dots to link; Ctrl+right-drag cuts; middle pans, wheel zooms" );

        Build( file, links );
        var settings = selection.Active != null && !Gui.Modern ? // the editor beside shows them
            MathF.Max( 320 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X * 0.36f ) : 0;
        if( ImGui.BeginChild( "##graph", new Vector2( settings > 0 ? -settings : 0, 0 ), ImGuiChildFlags.Borders, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoMove ) ) DrawGraph( file, links );
        ImGui.EndChild();
        if( Gui.Modern || selection.Active is not { } active ) return;
        ImGui.SameLine();
        ImGui.BeginChild( "##settings", default, ImGuiChildFlags.Borders );
        Gui.TextUnformatted( EffectSelection.NameOf( active ) );
        ImGui.Separator();
        using( new CommandRaii( file.Command ) ) {
            if( active is AvfxTexture texture ) TexturePicker( texture );
            active.Draw();
        }
        ImGui.EndChild();
    }

    private static List<(string Path, string Name)>? Common;

    /// <summary>The editor's list of handy game textures, by name.</summary>
    private static void TexturePicker( AvfxTexture texture ) {
        Common ??= [.. System.IO.File.ReadLines( System.IO.Path.Combine( Plugin.RootLocation, "Files", "useful_textures.txt" ) ).Select( l => l.Split( ' ', 2 ) ).Where( l => l.Length == 2 && Dalamud.GameFileExists( l[0] ) ).Select( l => (l[0], l[1]) )];
        ImGui.SetNextItemWidth( -1 );
        if( !Gui.BeginCombo( "##common", "常用贴图¦Handy textures" ) ) return;
        foreach( var (path, name) in Common ) {
            if( ( Plugin.TextureManager.GetTexture( path ) as TexturePreview )?.Wrap is { } picture ) {
                ImGui.Image( new ImTextureRef( null, new ImTextureID( ( nint )picture.Handle.Handle ) ), new Vector2( 28 ) );
                ImGui.SameLine();
            }
            if( Gui.Selectable( name ) ) CommandManager.Add( new VfxEditor.Parsing.ParsedSimpleCommand<string>( texture.Path.Parsed, path ) );
        }
        ImGui.EndCombo();
    }

    // ===== Layout =====

    private void Build( AvfxFile file, EffectLinks links ) {
        Boxes.Clear();
        var all = EffectBatch.All( file ).ToList();
        foreach( var node in all ) {
            var slots = links.Slots( node ).ToList();
            // Layers a particle does not use stay out of the way until it is selected.
            if( node is AvfxParticle && !selection.Has( node ) ) slots = [.. slots.Where( ( s, i ) => s.Links.Count > 0 || s.Name.StartsWith( "贴图 1" ) || s.Name.StartsWith( "模型" ) )];
            Boxes.Add( new Box { Node = node, Slots = slots, Size = new Vector2( Width, Header + Row * slots.Count + ( node is AvfxTexture ? Picture + 8 : slots.Count == 0 ? 4 : 2 ) ) } );
        }
        foreach( var gone in Places.Keys.Except( all ).ToList() ) Places.Remove( gone );
        if( Places.Count == 0 ) Arrange();
        foreach( var box in Boxes ) {
            // New nodes appear beside what uses them.
            if( !Places.TryGetValue( box.Node, out var at ) ) Places[box.Node] = at = Free( Boxes.FirstOrDefault( b => b.Slots.Any( s => s.Links.Any( l => l.To == box.Node ) ) && Places.ContainsKey( b.Node ) ) is { } user ? Places[user.Node] + new Vector2( Width + 70, 0 ) : Adding.At, box.Size );
            box.Position = at;
        }
    }

    private Vector2 Free( Vector2 at, Vector2 size ) {
        while( Boxes.Any( b => Places.TryGetValue( b.Node, out var p ) && at.X < p.X + b.Size.X + 10 && p.X < at.X + size.X + 10 && at.Y < p.Y + b.Size.Y + 10 && p.Y < at.Y + size.Y + 10 ) ) at.Y += 30;
        return at;
    }

    /// <summary>Columns by how far a node is from the start, each near what uses it.</summary>
    private void Arrange() {
        var depth = Boxes.ToDictionary( b => b.Node, b => b.Node switch { AvfxScheduler => 0, AvfxTimeline => 1, AvfxEmitter => 2, AvfxParticle or AvfxEffector or AvfxBinder => 3, _ => 4 } );
        for( var pass = 0; pass < Boxes.Count; pass++ ) {
            var moved = false;
            foreach( var b in Boxes ) foreach( var l in b.Slots.SelectMany( s => s.Links ) ) if( depth[l.To] <= depth[b.Node] && depth[b.Node] < 12 ) { depth[l.To] = depth[b.Node] + 1; moved = true; }
            if( !moved ) break;
        }
        // Long columns are folded until the whole is shaped like the window.
        var room = Vector2.Max( ImGui.GetContentRegionAvail(), new Vector2( 100 ) );
        var columns = Boxes.GroupBy( b => depth[b.Node] ).OrderBy( g => g.Key ).ToList();
        var heights = columns.Select( c => c.Sum( b => b.Size.Y + 18 ) ).ToList();
        var limit = Enumerable.Range( 1, 12 ).Select( k => heights.Max() / k ).MaxBy( h => MathF.Min( room.X / ( heights.Sum( c => MathF.Ceiling( c / h ) ) * ( Width + 80 ) ), room.Y / h ) );
        var order = new Dictionary<AvfxNode, float>();
        var x = 0f;
        foreach( var column in columns ) {
            var y = 0f;
            foreach( var box in column.OrderBy( b => Boxes.Where( u => order.ContainsKey( u.Node ) && u.Slots.Any( s => s.Links.Any( l => l.To == b.Node ) ) ).Select( u => order[u.Node] ).DefaultIfEmpty( float.MaxValue / 4 ).Min() ) ) {
                if( y > 0 && y + box.Size.Y > limit + 40 ) {
                    x += Width + 30;
                    y = 0;
                }
                Places[box.Node] = new Vector2( x, y );
                order[box.Node] = y;
                y += box.Size.Y + 18;
            }
            x += Width + 80;
        }
    }

    // ===== The graph =====

    private void DrawGraph( AvfxFile file, EffectLinks links ) {
        var before = Area;
        (Corner, Area) = (ImGui.GetCursorScreenPos(), Vector2.Max( ImGui.GetContentRegionAvail(), new Vector2( 50 ) ));
        if( Gui.Modern && Vector2.Distance( before, Area ) > 80 ) Fit = true; // its dock was resized
        ImGui.InvisibleButton( "##canvas", Area, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle );
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var io = ImGui.GetIO();
        var mouse = ImGui.GetMousePos();
        if( Fit && Boxes.Count > 0 ) {
            Vector2 low = Boxes.Select( b => b.Position ).Aggregate( Vector2.Min ), high = Boxes.Select( b => b.Position + b.Size ).Aggregate( Vector2.Max );
            Zoom = Math.Clamp( MathF.Min( Area.X / ( high.X - low.X + 60 ), Area.Y / ( high.Y - low.Y + 60 ) ), 0.12f, 1.2f );
            Pan = ( Area / Zoom - ( high - low ) ) / 2 - low;
            Fit = false;
        }
        if( hovered && io.MouseWheel != 0 ) {
            var under = ToGraph( mouse );
            Zoom = Math.Clamp( Zoom * MathF.Pow( 1.12f, io.MouseWheel ), 0.2f, 2.5f );
            Pan = ( mouse - Corner ) / Zoom - under;
        }
        if( held && ImGui.IsMouseDragging( ImGuiMouseButton.Middle, 0 ) ) Pan += io.MouseDelta / Zoom;

        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect( Corner, Corner + Area, true );
        draw.AddRectFilled( Corner, Corner + Area, 0xFF1E1C1B );
        for( var x = Pan.X % 50 * Zoom; x < Area.X; x += 50 * Zoom ) draw.AddLine( Corner + new Vector2( x, 0 ), Corner + new Vector2( x, Area.Y ), 0x18FFFFFF );
        for( var y = Pan.Y % 50 * Zoom; y < Area.Y; y += 50 * Zoom ) draw.AddLine( Corner + new Vector2( 0, y ), Corner + new Vector2( Area.X, y ), 0x18FFFFFF );

        // Links
        var curves = new List<(Vector2 A, Vector2 B, Action Cut)>();
        foreach( var box in Boxes ) for( var s = 0; s < box.Slots.Count; s++ ) foreach( var (to, cut) in box.Slots[s].Links )
            if( Boxes.FirstOrDefault( b => b.Node == to ) is { } target ) {
                Vector2 a = ToScreen( box.Output( s ) ), b = ToScreen( target.Input );
                curves.Add( (a, b, cut) );
                Curve( draw, a, b, selection.Has( box.Node ) || selection.Has( to ) ? Orange : to.GraphColor | 0xFF000000, 2.2f );
            }
        foreach( var box in Boxes ) DrawNode( draw, file, box );

        Interact( draw, file, links, curves, mouse, hovered, held );
        draw.PopClipRect();
        AddMenu( links );
        Menu.Draw( () => Boxes.Select( b => b.Node ), () => MoreMenu( links ) );
    }

    private void Curve( ImDrawListPtr draw, Vector2 a, Vector2 b, uint color, float width ) {
        var bend = MathF.Max( 40 * Zoom, MathF.Abs( b.X - a.X ) * 0.45f );
        draw.AddBezierCubic( a, a + new Vector2( bend, 0 ), b - new Vector2( bend, 0 ), b, color, MathF.Max( 1, width * Zoom ) );
    }

    private void Text( ImDrawListPtr draw, Vector2 at, uint color, string text, float width ) {
        var size = ImGui.GetFontSize() * 0.82f * Zoom / MathF.Max( 1, ImGuiHelpers.GlobalScale );
        if( size < 5 ) return;
        draw.PushClipRect( at, at + new Vector2( width * Zoom, size * 1.5f ), true );
        draw.AddText( ImGui.GetFont(), size, at, color, text );
        draw.PopClipRect();
    }

    private void DrawNode( ImDrawListPtr draw, AvfxFile file, Box box ) {
        Vector2 a = ToScreen( box.Position ), b = ToScreen( box.Position + box.Size );
        if( b.X < Corner.X || a.X > Corner.X + Area.X || b.Y < Corner.Y || a.Y > Corner.Y + Area.Y ) return;
        var off = EffectBatch.Visible( file, box.Node ) == false;
        var rounding = 6 * Zoom;
        draw.AddRectFilled( a, b, off ? 0xFF2A2827 : 0xFF383533, rounding );
        draw.AddRectFilled( a, new Vector2( b.X, a.Y + Header * Zoom ), off ? 0xFF454545 : box.Node.GraphColor | 0xFF000000, rounding, ImDrawFlags.RoundCornersTop );
        if( selection.Has( box.Node ) ) draw.AddRect( a, b, box.Node == selection.Active ? 0xFF9CD4FF : Orange, rounding, ImDrawFlags.None, 2 );
        Text( draw, a + new Vector2( 9, 5 ) * Zoom, off ? Grey : White, EffectSelection.NameOf( box.Node ), Width - 14 );
        for( var i = 0; i < box.Slots.Count; i++ ) {
            var pin = ToScreen( box.Output( i ) );
            var used = box.Slots[i].Links.Count > 0;
            Text( draw, new Vector2( a.X + 10 * Zoom, pin.Y - 8 * Zoom ), used ? 0xFFE0E0E0 : Grey, Gui.Name( box.Slots[i].Name ), Width - 24 );
            if( used ) draw.AddCircleFilled( pin, 5 * Zoom, Orange ); else draw.AddCircle( pin, 5 * Zoom, Grey, 0, 1.5f );
        }
        if( box.Node is not AvfxScheduler ) draw.AddCircleFilled( ToScreen( box.Input ), 5 * Zoom, 0xFFD0D0D0 );
        if( box.Node is AvfxTexture texture && ( Plugin.TextureManager.GetTexture( texture.Path.Value?.TrimEnd( ( char )0 ) ?? "" ) as TexturePreview )?.Wrap is { } picture ) {
            var corner = a + new Vector2( ( Width - Picture ) / 2, Header + 4 ) * Zoom;
            draw.AddImage( new ImTextureRef( null, new ImTextureID( ( nint )picture.Handle.Handle ) ), corner, corner + new Vector2( Picture * Zoom ) );
        }
    }

    private Box? BoxAt( Vector2 graph ) => Boxes.LastOrDefault( b => graph.X >= b.Position.X && graph.Y >= b.Position.Y && graph.X <= b.Position.X + b.Size.X && graph.Y <= b.Position.Y + b.Size.Y );

    private void Interact( ImDrawListPtr draw, AvfxFile file, EffectLinks links, List<(Vector2 A, Vector2 B, Action Cut)> curves, Vector2 mouse, bool hovered, bool held ) {
        var io = ImGui.GetIO();
        var at = ToGraph( mouse );

        if( Grabbing ) { // G: the selection follows the mouse
            foreach( var (node, start) in GrabStart ) if( Places.ContainsKey( node ) ) Places[node] = start + at - GrabAt;
            if( ImGui.IsMouseClicked( ImGuiMouseButton.Right ) || ImGui.IsKeyPressed( ImGuiKey.Escape, false ) ) { foreach( var (node, start) in GrabStart ) Places[node] = start; Grabbing = false; }
            else if( ImGui.IsMouseClicked( ImGuiMouseButton.Left ) || ImGui.IsKeyPressed( ImGuiKey.Enter, false ) ) Grabbing = false;
            return;
        }

        if( hovered && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) ) {
            var pin = Boxes.SelectMany( b => b.Slots.Select( ( s, i ) => (b, s, Distance: Vector2.Distance( b.Output( i ), at )) ) ).Where( p => p.Distance < 11 ).OrderBy( p => p.Distance ).FirstOrDefault();
            if( pin.b != null ) Pulling = (pin.b.Node, pin.s.Name);
            else if( BoxAt( at ) is { } box ) {
                if( io.KeyShift || io.KeyCtrl ) selection.Click( box.Node, true );
                else if( !selection.Has( box.Node ) ) selection.Click( box.Node, false );
                else { selection.Nodes.Remove( box.Node ); selection.Nodes.Add( box.Node ); } // becomes the active one
                Dragging = true;
                if( ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) ) file.SelectItem( box.Node );
            }
            else BoxFrom = mouse;
        }
        if( Dragging ) {
            if( ImGui.IsMouseDragging( ImGuiMouseButton.Left, 3 ) ) foreach( var node in selection.Nodes ) if( Places.ContainsKey( node ) ) Places[node] += io.MouseDelta / Zoom;
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) Dragging = false;
        }
        if( BoxFrom is { } from ) {
            Vector2 low = Vector2.Min( from, mouse ), high = Vector2.Max( from, mouse );
            draw.AddRectFilled( low, high, 0x202C9CFF );
            draw.AddRect( low, high, Orange );
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) {
                var inside = Boxes.Where( b => ToScreen( b.Position ).X < high.X && ToScreen( b.Position + b.Size ).X > low.X && ToScreen( b.Position ).Y < high.Y && ToScreen( b.Position + b.Size ).Y > low.Y ).Select( b => b.Node );
                if( Vector2.Distance( from, mouse ) < 4 ) { if( !io.KeyShift ) selection.Nodes.Clear(); }
                else selection.Set( io.KeyShift ? selection.Nodes.Union( inside ) : inside );
                BoxFrom = null;
            }
        }
        if( Pulling is { } pull ) {
            var source = Boxes.FirstOrDefault( b => b.Node == pull.Node );
            var slot = source?.Slots.FindIndex( s => s.Name == pull.Slot ) ?? -1;
            if( source == null || slot < 0 ) { Pulling = null; return; }
            var target = BoxAt( at );
            var fits = target != null && target != source && source.Slots[slot].Accepts( target.Node );
            Curve( draw, ToScreen( source.Output( slot ) ), fits ? ToScreen( target!.Input ) : mouse, fits ? 0xFF60E080 : target != null ? 0xFF6060E0 : White, 2.5f );
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) {
                Pulling = null;
                if( fits ) {
                    selection.Say( links.Connect( source.Node, target!.Node, pull.Slot ) ? "已连接¦Connected" : "已经连着了¦Already connected" );
                    selection.Touch();
                }
                else if( target == null && hovered ) { Adding = (source.Node, pull.Slot, at); Gui.OpenPopup( "##add" ); }
                else if( target != null && target != source ) selection.Say( "这两种节点不能这样连¦These do not connect" );
            }
            return;
        }
        if( hovered && !io.KeyCtrl && CutFrom == null && ImGui.IsMouseClicked( ImGuiMouseButton.Right ) ) RightFrom = mouse;
        if( RightFrom is { } pressed && ImGui.IsMouseReleased( ImGuiMouseButton.Right ) ) {
            RightFrom = null;
            if( Vector2.Distance( pressed, mouse ) <= 4 ) {
                var clicked = BoxAt( at );
                // A link counts when the mouse is within a few pixels of it.
                Wire = clicked != null ? null : curves.Where( c => Crosses( mouse - new Vector2( 6 ), mouse + new Vector2( 6 ), c.A, c.B ) || Crosses( mouse + new Vector2( -6, 6 ), mouse + new Vector2( 6, -6 ), c.A, c.B ) ).Select( c => c.Cut ).FirstOrDefault();
                Over = clicked?.Node;
                Adding = (null, null, at);
                Menu.Open( clicked == null ? [] : [clicked.Node] );
            }
        }
        // Ctrl + right drag cuts links, as in Blender.
        if( hovered && io.KeyCtrl && ImGui.IsMouseClicked( ImGuiMouseButton.Right ) ) CutFrom = mouse;
        if( CutFrom is { } knife ) {
            draw.AddLine( knife, mouse, 0xFF5050FF, 2 );
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Right ) ) {
                var cut = curves.Where( c => Crosses( knife, mouse, c.A, c.B ) ).Select( c => c.Cut ).ToList();
                links.Cut( cut );
                if( cut.Count > 0 ) { selection.Say( $"剪断 {cut.Count} 条¦Cut {cut.Count}" ); selection.Touch(); }
                CutFrom = null;
            }
            return;
        }

        if( !ImGui.IsWindowFocused( ImGuiFocusedFlags.RootAndChildWindows ) || io.WantTextInput || !hovered ) return;
        if( selection.HandleKeys( () => Boxes.Select( b => b.Node ), out var duplicated ) ) { if( duplicated ) PlaceCopies( at ); }
        else if( EffectSelection.Key( ImGuiKey.A, shift: true ) ) { Adding = (null, null, at); Gui.OpenPopup( "##add" ); }
        else if( EffectSelection.Key( ImGuiKey.G ) ) Grab( at );
        else if( EffectSelection.Key( ImGuiKey.Home ) ) Fit = true;
        else if( EffectSelection.Key( ImGuiKey.F ) && selection.Nodes.Count == 2 ) {
            // Joins the two selected, whichever way round fits.
            var (a, b) = (selection.Nodes[0], selection.Nodes[1]);
            selection.Say( links.Connect( a, b ) || links.Connect( b, a ) ? "已连接¦Connected" : "连不上¦These do not connect" );
            selection.Touch();
        }
    }

    private Vector2 GrabAt;

    private void Grab( Vector2 at ) {
        if( selection.Nodes.Count == 0 ) return;
        GrabStart = selection.Nodes.Where( Places.ContainsKey ).ToDictionary( n => n, n => Places[n] );
        (GrabAt, Grabbing) = (at, true);
    }

    private void PlaceCopies( Vector2 at ) {
        for( var i = 0; i < selection.Nodes.Count; i++ ) Places[selection.Nodes[i]] = at + new Vector2( 20, 20 + i * 60 );
        Grab( at );
    }

    private bool Crosses( Vector2 a, Vector2 b, Vector2 from, Vector2 to ) {
        static float Side( Vector2 p, Vector2 q, Vector2 r ) => ( q.X - p.X ) * ( r.Y - p.Y ) - ( q.Y - p.Y ) * ( r.X - p.X );
        var bend = MathF.Max( 40 * Zoom, MathF.Abs( to.X - from.X ) * 0.45f );
        Vector2 Point( float t ) { var u = 1 - t; return from * ( u * u * u ) + ( from + new Vector2( bend, 0 ) ) * ( 3 * u * u * t ) + ( to - new Vector2( bend, 0 ) ) * ( 3 * u * t * t ) + to * ( t * t * t ); }
        for( var i = 0; i < 24; i++ ) {
            Vector2 p = Point( i / 24f ), q = Point( ( i + 1 ) / 24f );
            if( Side( a, b, p ) > 0 != Side( a, b, q ) > 0 && Side( p, q, a ) > 0 != Side( p, q, b ) > 0 ) return true;
        }
        return false;
    }

    private void AddMenu( EffectLinks links ) {
        if( OpenAdd ) Gui.OpenPopup( "##add" );
        OpenAdd = false;
        if( !ImGui.BeginPopup( "##add" ) ) return;
        Gui.TextDisabled( Adding.Slot ?? "添加节点¦Add node" );
        if( Adding.From == null && Gui.Selectable( "一组完整粒子¦Emitter with particle" ) ) {
            selection.Set( [links.CreateSet()] );
            selection.Touch();
            Places.Clear();
            Fit = true;
        }
        var fits = Adding.From == null ? null : links.Slots( Adding.From ).FirstOrDefault( s => s.Name == Adding.Slot );
        foreach( var (kind, label) in Kinds ) {
            if( fits != null && !Fits( fits, kind ) ) continue;
            if( Gui.Selectable( label ) ) Add( links.Create( kind, Adding.From, Adding.Slot ) );
        }
        ImGui.EndPopup();
    }

    private void Add( AvfxNode node ) {
        Places[node] = Free( Adding.At, new Vector2( Width, 100 ) );
        selection.Set( [node] );
        selection.Touch();
    }

    private Vector2? RightFrom;
    private Action? Wire;   // the link under the menu
    private AvfxNode? Over; // the node under it

    /// <summary>The right-click menu's part about nodes and links.</summary>
    private void MoreMenu( EffectLinks links ) {
        ImGui.Separator();
        if( Wire != null && Gui.MenuItem( "断开这条连线¦Cut this link" ) ) { links.Cut( [Wire] ); selection.Touch(); }
        if( Over != null && Boxes.FirstOrDefault( b => b.Node == Over ) is { } box ) {
            var slots = links.Slots( Over ).ToList();
            if( slots.Count > 0 && Gui.BeginMenu( "添加并连接¦Add connected" ) ) {
                foreach( var slot in slots ) foreach( var (kind, label) in Kinds ) if( Fits( slot, kind ) && Gui.MenuItem( $"{Gui.Name( slot.Name )}##{label}" ) ) {
                    Adding.At = box.Position + new Vector2( Width + 70, 0 );
                    Add( links.Create( kind, Over, slot.Name ) );
                }
                ImGui.EndMenu();
            }
            if( Gui.BeginMenu( "断开¦Disconnect" ) ) {
                var after = slots.SelectMany( s => s.Links ).ToList();
                var before = Boxes.SelectMany( b => b.Slots ).SelectMany( s => s.Links ).Where( l => l.To == Over ).ToList();
                if( Gui.MenuItem( "它用到的¦From what it uses", "", false, after.Count > 0 ) ) links.Cut( after.Select( l => l.Cut ) );
                if( Gui.MenuItem( "用到它的¦From what uses it", "", false, before.Count > 0 ) ) links.Cut( before.Select( l => l.Cut ) );
                ImGui.EndMenu();
            }
            if( Gui.MenuItem( "连接选中的两个¦Join the two selected", "F", false, selection.Nodes.Count == 2 ) ) selection.Say( links.Connect( selection.Nodes[0], selection.Nodes[1] ) || links.Connect( selection.Nodes[1], selection.Nodes[0] ) ? "已连接¦Connected" : "连不上¦These do not connect" );
        }
        else {
            if( Gui.BeginMenu( "添加节点¦Add node" ) ) {
                if( Gui.MenuItem( "一组完整粒子¦Emitter with particle" ) ) { Add( links.CreateSet() ); Places.Clear(); Fit = true; }
                foreach( var (kind, label) in Kinds ) if( Gui.MenuItem( label ) ) Add( links.Create( kind ) );
                ImGui.EndMenu();
            }
            if( Gui.MenuItem( "整理¦Arrange" ) ) { Places.Clear(); Fit = true; }
            if( Gui.MenuItem( "显示全部¦Fit", "Home" ) ) Fit = true;
        }
    }

    /// <summary>A slot says what it takes when shown a node; its name tells the kind when there is none yet.</summary>
    private static bool Fits( EffectLinks.Slot slot, string kind ) => kind switch {
        "timeline" => slot.Name.StartsWith( "时间线" ), "emitter" => slot.Name.Contains( "发射器" ), "particle" => slot.Name.StartsWith( "粒子" ), "effector" => slot.Name.StartsWith( "效果器" ),
        "binder" => slot.Name.StartsWith( "绑定点" ), "model" => slot.Name.StartsWith( "模型" ) || slot.Name.StartsWith( "形状" ),
        _ => slot.Name.StartsWith( "贴图" ) || slot.Name[..2] is "法线" or "扭曲" or "反射" or "调色",
    };
}
