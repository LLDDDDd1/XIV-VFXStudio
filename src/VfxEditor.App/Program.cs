using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using Hexa.NET.ImGui.Backends.D3D11;
using Hexa.NET.ImGui.Backends.Win32;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Host;
using VfxEditor.Standalone.Preview;
using Device = SharpDX.Direct3D11.Device;

namespace VfxEditor.App;

/// <summary>
/// Desktop host: one Win32 window with a D3D11 swap chain, Dear ImGui (Hexa backends), and the upstream editor
/// windows drawn inside it. The editor core shares this D3D11 device for its own preview renderers.
/// </summary>
internal static unsafe class Program {
    private static nint Hwnd;
    private static Device Device;
    private static SwapChain SwapChain;
    private static RenderTargetView BackBufferView;
    private static int PendingWidth, PendingHeight;
    private static Win32.WndProc WndProcDelegate; // kept alive for the lifetime of the window
    private static bool Running = true;
    private static float DpiScale = 1f;
    private static readonly List<string> DroppedFiles = [];
    private static HostUi Ui;

    [STAThread]
    private static int Main( string[] args ) {
        try {
            Run( args );
            return 0;
        }
        catch( Exception e ) {
            var log = Path.Combine( AppContext.BaseDirectory, "crash.log" );
            File.WriteAllText( log, e.ToString() );
            MessageBox( 0, e.Message + "\n\n" + log, "VFX Editor", 0x10 );
            return 1;
        }
    }

    [DllImport( "user32.dll", CharSet = CharSet.Unicode )]
    private static extern int MessageBox( nint hWnd, string text, string caption, uint type );

    private static void Run( string[] args ) {
        ImGuiImplWin32.EnableDpiAwareness();
        CreateWindow();
        CreateDevice();

        // ImGui context first, so the editor core reuses it instead of creating its own.
        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext( context );
        Hexa.NET.ImPlot.ImPlot.SetImGuiContext( context );
        Hexa.NET.ImPlot.ImPlot.CreateContext();
        Hexa.NET.ImPlot.ImPlot.GetInputMap().Pan = ImGuiMouseButton.Middle; // the left button selects
        Hexa.NET.ImGuizmo.ImGuizmo.SetImGuiContext( context );

        var configDir = GetArg( args, "--config" ) ?? Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.ApplicationData ), "VfxEditorStandalone" );
        Directory.CreateDirectory( configDir );
        var firstRun = !File.Exists( Path.Combine( configDir, "imgui.ini" ) );
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard | ImGuiConfigFlags.DockingEnable;
        // Upstream was written against Dalamud's ImGui build, which tolerates some API misuse (e.g. SetCursorPos used to
        // grow a window). Recover from such user errors and log them instead of aborting the process.
        io.ConfigErrorRecovery = true;
        io.ConfigErrorRecoveryEnableAssert = false;
        io.ConfigErrorRecoveryEnableDebugLog = true; // at least one reporting channel is required
        io.ConfigErrorRecoveryEnableTooltip = false;
        io.IniFilename = ( byte* )Marshal.StringToHGlobalAnsi( Path.Combine( configDir, "imgui.ini" ) );

        DpiScale = ImGuiImplWin32.GetDpiScaleForHwnd( ( void* )Hwnd );
        if( DpiScale <= 0 ) DpiScale = 1f;
        Fonts.Load( DpiScale );
        Style.Apply( DpiScale );
        global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale = DpiScale;

        ImGuiImplWin32.SetCurrentContext( context );
        ImGuiImplD3D11.SetCurrentContext( context );
        ImGuiImplWin32.Init( ( void* )Hwnd );
        ImGuiImplD3D11.Init( new ID3D11DevicePtr( ( ID3D11Device* )Device.NativePointer ), new ID3D11DeviceContextPtr( ( ID3D11DeviceContext* )Device.ImmediateContext.NativePointer ) );

        // Editor core: shares our device, uses our texture service and key state.
        var gamePath = GetArg( args, "--game" ) ?? GameLocator.Find();
        Dalamud.TextureProvider = new D3DTextureProvider( Device );
        var logPath = Path.Combine( configDir, "VfxStudio.log" );
        File.WriteAllText( logPath, $"=== {DateTime.Now:O}\n" );
        var logLock = new object();
        Dalamud.OnLog += ( level, message ) => { lock( logLock ) File.AppendAllText( logPath, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}\n" ); };
        Dalamud.KeyState.Query = key => ( Win32.GetAsyncKeyState( ( int )key ) & 0x8000 ) != 0 && Win32.GetForegroundWindow() == Hwnd;
        Plugin.Initialize( new StandaloneOptions {
            RootLocation = AppContext.BaseDirectory,
            ConfigDirectory = configDir,
            GamePath = gamePath,
            Language = GameLocator.GuessLanguage( gamePath ),
            Headless = false,
            DeviceHandle = Device.NativePointer,
        } );

        var preview = new PreviewWindow( Device, Hwnd );
        Ui = new HostUi( gamePath, Hwnd, firstRun, preview );
        foreach( var file in args.Where( ( a, i ) => !a.StartsWith( "--" ) && ( i == 0 || args[i - 1] is not ("--capture" or "--export") ) && File.Exists( a ) ) ) OpenDropped( file );
        var openGame = GetArg( args, "--open" );
        if( openGame != null ) Ui.OpenGameFile( openGame );
        if( args.Contains( "--show-source" ) ) Ui.ShowSourcePicker();
        // Self-test: --capture out.png [--frames N] renders N frames, saves the window image and exits.
        if( GetArg( args, "--skill" ) is { } skill ) preview.PlaySkill( skill );
        if( GetArg( args, "--set" )?.Split( '=', 2 ) is [var parameter, var value] && Plugin.AvfxManager.Managers.SelectMany( m => m.Documents ).FirstOrDefault( d => d.File != null )?.File is { } edited )
            new global::VfxEditor.Automation.EditorParameter( edited, parameter ).Set( edited, new JsonObject { ["value"] = JsonNode.Parse( value ) } );
        if( GetArg( args, "--replace" ) is { } pair ) Ui.OpenReplace( pair );
        if( args.Contains( "--export" ) ) Ui.OpenExport( GetArg( args, "--export" ) is { } target && target.EndsWith( ".pmp" ) ? target : null );
        var capturePath = GetArg( args, "--capture" );
        var captureFrames = int.TryParse( GetArg( args, "--frames" ), out var cf ) ? cf : 90;
        var frame = 0;
        var script = GetArg( args, "--input" ) is { } input ? new InputScript( input ) : null;
        Scripted = script != null;
        Ui.WatchMods();
        if( capturePath == null ) Ui.Projects.StartKeeping();
        if( args.Contains( "--outliner" ) ) Ui.ToggleOutliner();
        if( args.Contains( "--graph" ) ) Ui.OpenGraph();

        Win32.ShowWindow( Hwnd, Win32.SW_SHOWMAXIMIZED );
        Win32.UpdateWindow( Hwnd );

        while( Running ) {
            while( Win32.PeekMessage( out var msg, 0, 0, 0, Win32.PM_REMOVE ) ) {
                Win32.TranslateMessage( msg );
                Win32.DispatchMessage( msg );
                if( msg.message == Win32.WM_QUIT ) Running = false;
            }
            if( !Running ) break;
            Ui.Shared.Work();

            if( Win32.IsIconic( Hwnd ) ) {
                Thread.Sleep( 50 );
                continue;
            }
            if( PendingWidth > 0 && PendingHeight > 0 ) {
                ResizeSwapChain( PendingWidth, PendingHeight );
                PendingWidth = PendingHeight = 0;
            }

            ImGuiImplD3D11.NewFrame();
            ImGuiImplWin32.NewFrame();
            script?.Play( frame );
            ImGui.NewFrame();
            Win32.UseInputMethod( Hwnd, ImGui.GetIO().WantTextInput );

            Dalamud.Framework.Tick();
            if( DroppedFiles.Count > 0 ) {
                foreach( var file in DroppedFiles ) OpenDropped( file );
                DroppedFiles.Clear();
            }
            Ui.Draw();

            ImGui.Render();
            var ctx = Device.ImmediateContext;
            ctx.OutputMerger.SetRenderTargets( BackBufferView );
            ctx.ClearRenderTargetView( BackBufferView, new SharpDX.Mathematics.Interop.RawColor4( 0.09f, 0.09f, 0.1f, 1f ) );
            ImGuiImplD3D11.RenderDrawData( ImGui.GetDrawData() );
            if( capturePath != null && ++frame == captureFrames ) {
                using( var backBuffer = SwapChain.GetBackBuffer<Texture2D>( 0 ) ) FrameCapture.SavePng( Device, backBuffer, capturePath );
                Running = false;
            }
            SwapChain.Present( 1, PresentFlags.None );

            if( Ui.QuitRequested ) Running = false;
        }

        Ui.Projects.Close();
        Ui.Shared.Dispose();
        Plugin.Shutdown();
        ImGuiImplD3D11.Shutdown();
        ImGuiImplWin32.Shutdown();
        ImGui.DestroyContext();
        BackBufferView?.Dispose();
        SwapChain?.Dispose();
        Win32.DestroyWindow( Hwnd );
    }

    private static string GetArg( string[] args, string name ) {
        var i = Array.IndexOf( args, name );
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static void OpenDropped( string path ) {
        if( path.EndsWith( ".pmp", StringComparison.OrdinalIgnoreCase ) ) Ui.OpenMod( path );
        else if( path.EndsWith( ".vfxproj", StringComparison.OrdinalIgnoreCase ) ) Ui.Projects.Open( path );
        else if( path.EndsWith( ".json", StringComparison.OrdinalIgnoreCase ) ) Ui.OpenSpec( path );
        else Ui.OpenLocalFile( path );
    }

    private static void CreateWindow() {
        WndProcDelegate = WndProc;
        var instance = Win32.GetModuleHandle( null );
        var className = Marshal.StringToHGlobalUni( "VfxEditorStandalone" );
        var wc = new Win32.WNDCLASSEX {
            cbSize = ( uint )sizeof( Win32.WNDCLASSEX ),
            style = Win32.CS_CLASSDC,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate( WndProcDelegate ),
            hInstance = instance,
            hCursor = Win32.LoadCursor( 0, Win32.IDC_ARROW ),
            lpszClassName = className,
        };
        if( Win32.RegisterClassEx( ref wc ) == 0 ) throw new InvalidOperationException( "RegisterClassEx failed" );
        Hwnd = Win32.CreateWindowEx( 0, "VfxEditorStandalone", "VFX Editor Standalone", Win32.WS_OVERLAPPEDWINDOW,
            Win32.CW_USEDEFAULT, Win32.CW_USEDEFAULT, 1600, 960, 0, 0, instance, 0 );
        if( Hwnd == 0 ) throw new InvalidOperationException( "CreateWindowEx failed" );
        Win32.DragAcceptFiles( Hwnd, true );
    }

    private static void CreateDevice() {
        var desc = new SwapChainDescription {
            BufferCount = 2,
            ModeDescription = new ModeDescription( 0, 0, new Rational( 60, 1 ), Format.R8G8B8A8_UNorm ),
            Usage = Usage.RenderTargetOutput,
            OutputHandle = Hwnd,
            SampleDescription = new SampleDescription( 1, 0 ),
            IsWindowed = true,
            SwapEffect = SwapEffect.Discard,
            Flags = SwapChainFlags.AllowModeSwitch,
        };
        Device.CreateWithSwapChain( DriverType.Hardware, DeviceCreationFlags.BgraSupport, desc, out Device, out SwapChain );
        using var factory = SwapChain.GetParent<Factory>();
        factory.MakeWindowAssociation( Hwnd, WindowAssociationFlags.IgnoreAltEnter );
        CreateBackBufferView();
    }

    private static void CreateBackBufferView() {
        using var backBuffer = SwapChain.GetBackBuffer<Texture2D>( 0 );
        BackBufferView = new RenderTargetView( Device, backBuffer );
    }

    private static void ResizeSwapChain( int width, int height ) {
        BackBufferView?.Dispose();
        SwapChain.ResizeBuffers( 0, width, height, Format.Unknown, SwapChainFlags.None );
        CreateBackBufferView();
    }

    private static bool Scripted; // a self-test is at the controls

    private static nint WndProc( nint hWnd, uint msg, nuint wParam, nint lParam ) {
        if( !Scripted && ImGui.GetCurrentContext().Handle != null && ImGuiImplWin32.WndProcHandler( hWnd, msg, wParam, lParam ) != 0 ) return 1;

        switch( msg ) {
            case Win32.WM_SIZE:
                if( ( uint )wParam != 1 ) { // SIZE_MINIMIZED
                    PendingWidth = Win32.LoWord( lParam );
                    PendingHeight = Win32.HiWord( lParam );
                }
                return 0;
            case Win32.WM_SYSCOMMAND:
                if( ( ( uint )wParam & 0xFFF0 ) == Win32.SC_KEYMENU ) return 0; // no Alt menu
                break;
            case Win32.WM_DROPFILES: {
                var count = Win32.DragQueryFile( lParam == 0 ? ( nint )wParam : ( nint )wParam, 0xFFFFFFFF, null, 0 );
                var buffer = stackalloc char[1024];
                for( uint i = 0; i < count; i++ ) {
                    var len = Win32.DragQueryFile( ( nint )wParam, i, buffer, 1024 );
                    DroppedFiles.Add( new string( buffer, 0, ( int )len ) );
                }
                Win32.DragFinish( ( nint )wParam );
                return 0;
            }
            case Win32.WM_CLOSE:
                Running = false;
                return 0;
            case Win32.WM_DESTROY:
                Win32.PostQuitMessage( 0 );
                return 0;
        }
        return Win32.DefWindowProc( hWnd, msg, wParam, lParam );
    }
}
