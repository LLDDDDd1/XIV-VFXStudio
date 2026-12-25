using System;
using System.IO;
using VfxEditor.Standalone;
using VfxEditor.Data.Command;

namespace VfxEditor.FileBrowser {
    public static class FileBrowserManager {
        private static FileBrowserDialog Dialog;
        private static string SavedPath = ".";
        private static Action<bool, string> Callback;
        private static Action Open; // the same question again, when the place chosen could not be written
        private static bool Saving;

        /// <summary>standalone: Windows' own window for saving, given the extension and a name; null for this one.</summary>
        public static Func<string, string, string> SaveWindow;
        private static (string Extension, string Name, CommandManager Command)? Asked;

        public static void Dispose() {
            Reset();
        }

        public static void OpenFileDialog( string title, string filters, Action<bool, string> callback ) {
            SetDialog( "OpenFileDialog", title, filters, ".", "", false, ImGuiFileDialogFlags.SelectOnly, false, callback );
        }

        public static void OpenFileModal( string title, string filters, Action<bool, string> callback ) {
            SetDialog( "OpenFileDialog", title, filters, ".", "", true, ImGuiFileDialogFlags.SelectOnly, false, callback );
        }

        public static void SaveFileDialog( string title, string filters, string defaultFileName, string defaultExtension, Action<bool, string> callback ) {
            SetDialog( "SaveFileDialog", title, filters, defaultFileName, defaultExtension, false, ImGuiFileDialogFlags.ConfirmOverwrite, false, callback );
        }

        // These 2 aren't actually used, but save them just in case
        public static void OpenFolderDialog( string title, Action<bool, string> callback ) {
            SetDialog( "OpenFolderDialog", title, "", ".", "", false, ImGuiFileDialogFlags.SelectOnly, true, callback );
        }
        public static void SaveFolderDialog( string title, string defaultFolderName, Action<bool, string> callback ) {
            SetDialog( "SaveFolderDialog", title, "", defaultFolderName, "", false, ImGuiFileDialogFlags.None, true, callback );
        }

        private static void SetDialog(
            string id,
            string title,
            string filters,
            string defaultFileName,
            string defaultExtension,
            bool modal,
            ImGuiFileDialogFlags flags,
            bool folderDialog,
            Action<bool, string> callback
        ) {
            Reset();
            Callback = callback;
            Saving = id is "SaveFileDialog" or "SaveFolderDialog";
            Open = () => SetDialog( id, title, filters, defaultFileName, defaultExtension, modal, flags, folderDialog, callback );
            if( SaveWindow != null && id == "SaveFileDialog" ) { // asked at the end of the frame, not in the middle of a page
                Asked = (defaultExtension, defaultFileName, CommandManager.Current);
                return;
            }
            // Save CommandManager so we can use it for later
            Dialog = new FileBrowserDialog( id, title, modal, flags, folderDialog, filters, SavedPath, defaultFileName, defaultExtension, CommandManager.Current );
            Dialog.Show();
        }

        public static void Draw() {
            if( Asked is { } asked ) {
                Asked = null;
                var path = SaveWindow( asked.Extension, asked.Name ) ?? "";
                Done( path.Length > 0, path, asked.Command );
                return;
            }
            if( Dialog == null ) return;
            if( Dialog.Draw() ) {
                SavedPath = Dialog.GetCurrentPath();
                Plugin.Configuration.AddFileBrowserRecent( SavedPath );
                Done( Dialog.GetIsOk(), Dialog.GetResult(), Dialog.Command );
            }
        }

        /// <summary>
        /// standalone: whatever goes wrong with the file is said, and is not the end of the program. One that could not be written may go
        /// elsewhere: this window opens again, Windows' own when asked to.
        /// </summary>
        private static void Done( bool ok, string path, CommandManager manager ) {
            var (callback, again, saving) = (Callback, Open, Saving);
            Reset(); // before, or what it opens next would be closed
            using var command = new CommandRaii( manager );
            var before = Stamp( path );
            try {
                callback( ok, path );
                if( ok && saving && Stamp( path ) is { } now && now != before ) Notices.Exported( path ); // some write later, and say so themselves
            }
            catch( Exception e ) {
                if( !saving ) { Notices.NotRead( e, path ); return; }
                Notices.NotWritten( e, path, SaveWindow == null ? null : again );
                if( SaveWindow == null ) again();
            }
        }

        private static (long, DateTime)? Stamp( string path ) => string.IsNullOrEmpty( path ) || !File.Exists( path ) ? null : (new FileInfo( path ).Length, File.GetLastWriteTimeUtc( path ));

        private static void Reset() {
            Dialog?.Dispose();
            Dialog?.Hide();
            Dialog = null;
            Callback = null;
            Open = null;
            Asked = null;
        }
    }
}
