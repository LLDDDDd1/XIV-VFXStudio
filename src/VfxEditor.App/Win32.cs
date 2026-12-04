using System.Runtime.InteropServices;

namespace VfxEditor.App;

/// <summary>The handful of Win32 calls needed to host one window and run a message loop.</summary>
internal static unsafe partial class Win32 {
    [DllImport( "imm32.dll" )]
    private static extern bool ImmAssociateContextEx( nint window, nint context, uint flags );
    private static bool? InputMethod;

    /// <summary>Input methods (Chinese, Japanese…) swallow letter keys, so they are only on while text is being typed.</summary>
    public static void UseInputMethod( nint window, bool on ) {
        if( InputMethod == on ) return;
        InputMethod = on;
        ImmAssociateContextEx( window, 0, on ? 0x10u : 0u ); // IACE_DEFAULT brings the window's own back
    }

    public delegate nint WndProc( nint hWnd, uint msg, nuint wParam, nint lParam );

    [StructLayout( LayoutKind.Sequential, CharSet = CharSet.Unicode )]
    public struct WNDCLASSEX {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public nint lpszMenuName;
        public nint lpszClassName;
        public nint hIconSm;
    }

    [StructLayout( LayoutKind.Sequential )]
    public struct MSG {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
        public uint lPrivate;
    }

    [StructLayout( LayoutKind.Sequential )]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public const uint WM_DESTROY = 0x0002;
    public const uint WM_SIZE = 0x0005;
    public const uint WM_CLOSE = 0x0010;
    public const uint WM_QUIT = 0x0012;
    public const uint WM_SYSCOMMAND = 0x0112;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_DROPFILES = 0x0233;
    public const uint SC_KEYMENU = 0xF100;
    public const uint CS_HREDRAW = 0x0002, CS_VREDRAW = 0x0001, CS_CLASSDC = 0x0040;
    public const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    public const int CW_USEDEFAULT = unchecked(( int )0x80000000);
    public const int SW_SHOWMAXIMIZED = 3;
    public const uint PM_REMOVE = 0x0001;
    public const int IDC_ARROW = 32512;
    public const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

    [LibraryImport( "user32.dll", EntryPoint = "RegisterClassExW" )]
    public static partial ushort RegisterClassEx( ref WNDCLASSEX wc );

    [LibraryImport( "user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16 )]
    public static partial nint CreateWindowEx( uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param );

    [LibraryImport( "user32.dll", EntryPoint = "DefWindowProcW" )]
    public static partial nint DefWindowProc( nint hWnd, uint msg, nuint wParam, nint lParam );

    [LibraryImport( "user32.dll", EntryPoint = "PeekMessageW" )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool PeekMessage( out MSG msg, nint hWnd, uint min, uint max, uint remove );

    [LibraryImport( "user32.dll" )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool TranslateMessage( in MSG msg );

    [LibraryImport( "user32.dll", EntryPoint = "DispatchMessageW" )]
    public static partial nint DispatchMessage( in MSG msg );

    [LibraryImport( "user32.dll" )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool ShowWindow( nint hWnd, int cmd );

    [LibraryImport( "user32.dll" )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool UpdateWindow( nint hWnd );

    [LibraryImport( "user32.dll" )]
    public static partial void PostQuitMessage( int code );

    [LibraryImport( "user32.dll", EntryPoint = "LoadCursorW" )]
    public static partial nint LoadCursor( nint instance, nint name );

    [LibraryImport( "user32.dll" )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool DestroyWindow( nint hWnd );

    [LibraryImport( "user32.dll" )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool SetWindowPos( nint hWnd, nint after, int x, int y, int cx, int cy, uint flags );

    [LibraryImport( "user32.dll", EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16 )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool SetWindowText( nint hWnd, string text );

    [LibraryImport( "user32.dll" )]
    public static partial short GetAsyncKeyState( int key );

    [LibraryImport( "user32.dll" )]
    public static partial nint GetForegroundWindow();

    [LibraryImport( "user32.dll" )]
    [return: MarshalAs( UnmanagedType.Bool )]
    public static partial bool IsIconic( nint hWnd );

    [LibraryImport( "kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16 )]
    public static partial nint GetModuleHandle( string name );

    [LibraryImport( "shell32.dll" )]
    public static partial void DragAcceptFiles( nint hWnd, [MarshalAs( UnmanagedType.Bool )] bool accept );

    [LibraryImport( "shell32.dll", EntryPoint = "DragQueryFileW" )]
    public static partial uint DragQueryFile( nint hDrop, uint index, char* file, uint size );

    [LibraryImport( "shell32.dll" )]
    public static partial void DragFinish( nint hDrop );

    public static ushort LoWord( nint v ) => ( ushort )( ( long )v & 0xFFFF );
    public static ushort HiWord( nint v ) => ( ushort )( ( ( long )v >> 16 ) & 0xFFFF );
}
