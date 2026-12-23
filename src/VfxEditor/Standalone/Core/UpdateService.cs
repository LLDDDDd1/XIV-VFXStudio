#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace VfxEditor.Standalone.Core {
    public enum UpdateStatus {
        Unknown,
        Checking,
        UpToDate,
        UpdateAvailable,
        NoReleaseYet,
        Error,
    }

    public sealed class UpdateCheckResult {
        public UpdateStatus Status { get; init; }
        public string CurrentVersion { get; init; } = "";
        public string LatestVersion { get; init; } = "";
        public string ReleaseName { get; init; } = "";
        public string ReleaseUrl { get; init; } = "";
        public string ReleaseNotes { get; init; } = "";
        public string AssetName { get; init; } = "";
        public string AssetUrl { get; init; } = "";
        public long AssetSize { get; init; }
        public string Sha256Url { get; init; } = "";
        public DateTimeOffset? PublishedAt { get; init; }
        public bool FromCache { get; init; }
        public bool IsIgnored { get; init; }
        public string ErrorMessage { get; init; } = "";

        public bool HasUpdate => Status == UpdateStatus.UpdateAvailable;
        public bool CanAutoDownload => HasUpdate && !string.IsNullOrEmpty( AssetUrl );
    }

    public sealed class UpdateInstallInfo {
        public string InstallRoot { get; init; } = "";
        public bool IsSeparatedLayout { get; init; }
        public bool HasBundledRuntime { get; init; }
        public bool IsDevBuild { get; init; }
        public bool HasGuiLauncher { get; init; }
        public bool HasCliLauncher { get; init; }
        public bool CanSelfUpdate => !IsDevBuild && !string.IsNullOrEmpty( InstallRoot ) && Directory.Exists( InstallRoot );
    }

    /// <summary>
    /// Shared GitHub Releases update checker and unified single-directory self-updater for both GUI and CLI.
    /// Updating replaces the shared app/ directory and root launchers so GUI (XIV-VFXStudio.exe) and CLI (vfx.exe) stay in lockstep.
    /// </summary>
    public static class UpdateService {
        public const string DefaultRepo = "LLDDDDd1/XIV-VFXStudio";
        public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours( 24 );

        private sealed class StateFile {
            public bool AutoCheck { get; set; } = true;
            public DateTime? LastCheckedUtc { get; set; }
            public string IgnoredVersion { get; set; } = "";
            public string LatestVersion { get; set; } = "";
            public string ReleaseName { get; set; } = "";
            public string ReleaseUrl { get; set; } = "";
            public string ReleaseNotes { get; set; } = "";
            public string AssetName { get; set; } = "";
            public string AssetUrl { get; set; } = "";
            public long AssetSize { get; set; }
            public string Sha256Url { get; set; } = "";
            public DateTimeOffset? PublishedAt { get; set; }
        }

        private sealed class GitHubRelease {
            [JsonPropertyName( "tag_name" )] public string TagName { get; set; } = "";
            [JsonPropertyName( "name" )] public string Name { get; set; } = "";
            [JsonPropertyName( "html_url" )] public string HtmlUrl { get; set; } = "";
            [JsonPropertyName( "body" )] public string Body { get; set; } = "";
            [JsonPropertyName( "published_at" )] public DateTimeOffset? PublishedAt { get; set; }
            [JsonPropertyName( "draft" )] public bool Draft { get; set; }
            [JsonPropertyName( "prerelease" )] public bool Prerelease { get; set; }
            [JsonPropertyName( "assets" )] public List<GitHubAsset> Assets { get; set; } = new();
        }

        private sealed class GitHubAsset {
            [JsonPropertyName( "name" )] public string Name { get; set; } = "";
            [JsonPropertyName( "browser_download_url" )] public string DownloadUrl { get; set; } = "";
            [JsonPropertyName( "size" )] public long Size { get; set; }
        }

        private static readonly object StateLock = new();
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

        private static HttpClient CreateHttp( TimeSpan timeout ) {
            var handler = new HttpClientHandler {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            };
            var http = new HttpClient( handler ) { Timeout = timeout };
            http.DefaultRequestHeaders.UserAgent.Add( new ProductInfoHeaderValue( "XIV-VFXStudio", CurrentVersion ) );
            http.DefaultRequestHeaders.Accept.Add( new MediaTypeWithQualityHeaderValue( "application/vnd.github+json" ) );
            return http;
        }

        public static string Repository =>
            Environment.GetEnvironmentVariable( "VFXSTUDIO_UPDATE_REPO" ) is { Length: > 0 } env ? env.Trim() : DefaultRepo;

        public static string ReleasesPageUrl => $"https://github.com/{Repository}/releases";

        public static string CurrentVersion {
            get {
                var asm = Assembly.GetEntryAssembly() ?? typeof( UpdateService ).Assembly;
                var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if( !string.IsNullOrWhiteSpace( info ) ) {
                    var plus = info.IndexOf( '+' );
                    return NormalizeVersionString( plus >= 0 ? info[..plus] : info );
                }
                var v = asm.GetName().Version;
                return v != null ? $"{v.Major}.{v.Minor}.{Math.Max( 0, v.Build )}" : "0.0.0";
            }
        }

        private static string ConfigDir {
            get {
                if( Environment.GetEnvironmentVariable( "VFX_CONFIG_DIR" ) is { Length: > 0 } dir ) return dir;
                if( Dalamud.PluginInterface?.ConfigDirectory?.ToString() is { Length: > 0 } plugDir ) return plugDir;
                return Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.ApplicationData ), "VfxEditorStandalone" );
            }
        }

        private static string StatePath => Path.Combine( ConfigDir, "update-state.json" );

        public static bool AutoCheckEnabled {
            get => LoadState().AutoCheck;
            set {
                lock( StateLock ) {
                    var state = LoadState();
                    if( state.AutoCheck == value ) return;
                    state.AutoCheck = value;
                    SaveState( state );
                }
            }
        }

        public static void IgnoreVersion( string version ) {
            lock( StateLock ) {
                var state = LoadState();
                state.IgnoredVersion = NormalizeVersionString( version );
                SaveState( state );
            }
        }

        public static void ClearIgnoredVersion() {
            lock( StateLock ) {
                var state = LoadState();
                state.IgnoredVersion = "";
                SaveState( state );
            }
        }

        /// <summary>Returns cached update status without performing network I/O.</summary>
        public static UpdateCheckResult GetCachedResult() {
            var state = LoadState();
            if( string.IsNullOrEmpty( state.LatestVersion ) ) {
                return new UpdateCheckResult { Status = UpdateStatus.Unknown, CurrentVersion = CurrentVersion };
            }
            return BuildResultFromState( state, fromCache: true );
        }

        /// <summary>
        /// Checks GitHub Releases (or VFXSTUDIO_UPDATE_FEED override) for a newer unified GUI+CLI release.
        /// Uses a 24-hour local cache unless <paramref name="force"/> is true.
        /// </summary>
        public static async Task<UpdateCheckResult> CheckForUpdatesAsync( bool force = false, CancellationToken ct = default ) {
            var state = LoadState();
            var current = CurrentVersion;

            if( !force && state.LastCheckedUtc is { } last && ( DateTime.UtcNow - last ) < AutoCheckInterval && !string.IsNullOrEmpty( state.LatestVersion ) ) {
                return BuildResultFromState( state, fromCache: true );
            }

            try {
                string rawJson;
                var feedOverride = Environment.GetEnvironmentVariable( "VFXSTUDIO_UPDATE_FEED" );
                if( !string.IsNullOrWhiteSpace( feedOverride ) && File.Exists( feedOverride ) ) {
                    rawJson = await File.ReadAllTextAsync( feedOverride, ct ).ConfigureAwait( false );
                }
                else {
                    var url = !string.IsNullOrWhiteSpace( feedOverride )
                        ? feedOverride.Trim()
                        : $"https://api.github.com/repos/{Repository}/releases/latest";

                    using var http = CreateHttp( TimeSpan.FromSeconds( 6 ) );
                    using var resp = await http.GetAsync( url, ct ).ConfigureAwait( false );
                    if( resp.StatusCode == HttpStatusCode.NotFound ) {
                        return new UpdateCheckResult {
                            Status = UpdateStatus.NoReleaseYet,
                            CurrentVersion = current,
                            ReleaseUrl = ReleasesPageUrl,
                        };
                    }
                    if( resp.StatusCode == HttpStatusCode.Forbidden || ( int )resp.StatusCode == 429 ) {
                        return new UpdateCheckResult {
                            Status = UpdateStatus.Error,
                            CurrentVersion = current,
                            ReleaseUrl = ReleasesPageUrl,
                            ErrorMessage = "GitHub API 访问受限，请稍后再试¦GitHub API rate limit reached, please try again later",
                        };
                    }
                    resp.EnsureSuccessStatusCode();
                    rawJson = await resp.Content.ReadAsStringAsync( ct ).ConfigureAwait( false );
                }

                var release = JsonSerializer.Deserialize<GitHubRelease>( rawJson, JsonOpts );
                if( release == null || string.IsNullOrWhiteSpace( release.TagName ) ) {
                    return new UpdateCheckResult {
                        Status = UpdateStatus.NoReleaseYet,
                        CurrentVersion = current,
                        ReleaseUrl = ReleasesPageUrl,
                    };
                }

                var latest = NormalizeVersionString( release.TagName );
                var installInfo = DetectInstall();
                var preferNoRuntime = !installInfo.IsDevBuild && !installInfo.HasBundledRuntime;
                var asset = PickUnifiedAsset( release.Assets, preferNoRuntime );
                var shaAsset = PickSha256Asset( release.Assets, asset?.Name );

                lock( StateLock ) {
                    state = LoadState();
                    state.LastCheckedUtc = DateTime.UtcNow;
                    state.LatestVersion = latest;
                    state.ReleaseName = string.IsNullOrWhiteSpace( release.Name ) ? $"v{latest}" : release.Name;
                    state.ReleaseUrl = string.IsNullOrWhiteSpace( release.HtmlUrl ) ? ReleasesPageUrl : release.HtmlUrl;
                    state.ReleaseNotes = release.Body ?? "";
                    state.AssetName = asset?.Name ?? "";
                    state.AssetUrl = asset?.DownloadUrl ?? "";
                    state.AssetSize = asset?.Size ?? 0;
                    state.Sha256Url = shaAsset?.DownloadUrl ?? "";
                    state.PublishedAt = release.PublishedAt;
                    SaveState( state );
                }

                return BuildResultFromState( state, fromCache: false );
            }
            catch( OperationCanceledException ) {
                throw;
            }
            catch( Exception e ) {
                return new UpdateCheckResult {
                    Status = UpdateStatus.Error,
                    CurrentVersion = current,
                    ReleaseUrl = ReleasesPageUrl,
                    ErrorMessage = e.Message,
                };
            }
        }

        /// <summary>Detects whether the app/CLI is running from a packaged unified single-directory installation.</summary>
        public static UpdateInstallInfo DetectInstall() {
            var baseDir = Path.GetFullPath( AppContext.BaseDirectory ).TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar );
            var normalized = baseDir.Replace( '\\', '/' );
            var isDev = normalized.Contains( "/bin/Debug/", StringComparison.OrdinalIgnoreCase )
                || normalized.Contains( "/bin/Release/", StringComparison.OrdinalIgnoreCase )
                || normalized.Contains( "/bin/x64/", StringComparison.OrdinalIgnoreCase )
                || normalized.EndsWith( "/bin/Debug", StringComparison.OrdinalIgnoreCase )
                || normalized.EndsWith( "/bin/Release", StringComparison.OrdinalIgnoreCase );

            if( isDev ) {
                return new UpdateInstallInfo { InstallRoot = baseDir, IsDevBuild = true };
            }

            var leaf = Path.GetFileName( baseDir );
            var parent = Path.GetDirectoryName( baseDir );
            if( string.Equals( leaf, "app", StringComparison.OrdinalIgnoreCase ) && !string.IsNullOrEmpty( parent ) ) {
                var hasRuntime = Directory.Exists( Path.Combine( parent, "runtime" ) );
                var hasGui = File.Exists( Path.Combine( parent, "XIV-VFXStudio.exe" ) ) || File.Exists( Path.Combine( parent, "FFXIV-VFX-Studio.exe" ) );
                var hasCli = File.Exists( Path.Combine( parent, "vfx.exe" ) );
                if( hasRuntime || hasGui || hasCli ) {
                    return new UpdateInstallInfo {
                        InstallRoot = parent,
                        IsSeparatedLayout = true,
                        HasBundledRuntime = hasRuntime,
                        IsDevBuild = false,
                        HasGuiLauncher = hasGui,
                        HasCliLauncher = hasCli,
                    };
                }
            }

            return new UpdateInstallInfo {
                InstallRoot = baseDir,
                IsSeparatedLayout = false,
                HasBundledRuntime = Directory.Exists( Path.Combine( baseDir, "runtime" ) ),
                IsDevBuild = false,
                HasGuiLauncher = File.Exists( Path.Combine( baseDir, "XIV-VFXStudio.exe" ) ) || File.Exists( Path.Combine( baseDir, "FFXIV-VFX-Studio.exe" ) ),
                HasCliLauncher = File.Exists( Path.Combine( baseDir, "vfx.exe" ) ),
            };
        }

        /// <summary>
        /// Downloads the unified release zip (containing both GUI and CLI), verifies SHA-256 if provided,
        /// extracts it to a staging directory, and launches a detached updater script that waits for all
        /// GUI + CLI processes in this install directory to exit, replaces everything together, and optionally relaunches the GUI.
        /// </summary>
        public static async Task<(bool Ok, string Message)> DownloadAndApplyUpdateAsync(
            UpdateCheckResult update,
            bool relaunchGui,
            Action<string, float>? progress = null,
            string? installRootOverride = null,
            CancellationToken ct = default ) {
            if( update == null || !update.CanAutoDownload ) {
                return (false, "当前发布版本未包含可自动下载的压缩包，请前往 GitHub Releases 手动下载¦No downloadable release zip found; please download from GitHub Releases");
            }

            var install = string.IsNullOrWhiteSpace( installRootOverride )
                ? DetectInstall()
                : new UpdateInstallInfo {
                    InstallRoot = Path.GetFullPath( installRootOverride ),
                    IsSeparatedLayout = Directory.Exists( Path.Combine( installRootOverride, "app" ) ) || Directory.Exists( Path.Combine( installRootOverride, "runtime" ) ),
                    IsDevBuild = false,
                };

            if( !install.CanSelfUpdate ) {
                return (false, "当前为开发构建目录，请前往 GitHub Releases 下载正式发行包¦Running from a development build directory; download the release package from GitHub Releases");
            }

            var workRoot = Path.Combine( StudioPaths.UpdateTempDir, NormalizeVersionString( update.LatestVersion ) );
            var zipPath = Path.Combine( workRoot, string.IsNullOrWhiteSpace( update.AssetName ) ? "update.zip" : update.AssetName );
            var stageDir = Path.Combine( workRoot, "stage" );

            try {
                if( Directory.Exists( workRoot ) ) Directory.Delete( workRoot, true );
                Directory.CreateDirectory( workRoot );

                // 1. Download (supports local file:// or filesystem paths for offline/automated testing)
                progress?.Invoke( "正在下载更新包…¦Downloading update package…", 0.05f );
                if( File.Exists( update.AssetUrl ) ) {
                    File.Copy( update.AssetUrl, zipPath, true );
                }
                else if( Uri.TryCreate( update.AssetUrl, UriKind.Absolute, out var uri ) && uri.IsFile ) {
                    File.Copy( uri.LocalPath, zipPath, true );
                }
                else {
                    using var http = CreateHttp( TimeSpan.FromMinutes( 10 ) );
                    using var resp = await http.GetAsync( update.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct ).ConfigureAwait( false );
                    resp.EnsureSuccessStatusCode();
                    var total = resp.Content.Headers.ContentLength ?? update.AssetSize;
                    await using var src = await resp.Content.ReadAsStreamAsync( ct ).ConfigureAwait( false );
                    await using var dst = File.Create( zipPath );
                    var buffer = new byte[65536];
                    long readTotal = 0;
                    int n;
                    while( ( n = await src.ReadAsync( buffer, ct ).ConfigureAwait( false ) ) > 0 ) {
                        await dst.WriteAsync( buffer.AsMemory( 0, n ), ct ).ConfigureAwait( false );
                        readTotal += n;
                        if( total > 0 ) {
                            var frac = 0.05f + 0.70f * Math.Clamp( ( float )readTotal / total, 0f, 1f );
                            progress?.Invoke( $"正在下载 {FormatBytes( readTotal )} / {FormatBytes( total )}…¦Downloading {FormatBytes( readTotal )} / {FormatBytes( total )}…", frac );
                        }
                    }
                }

                // 2. Verify SHA-256. A downloaded package is only installed with a matching checksum;
                //    a local package (offline tests) may come without one.
                var localPackage = File.Exists( update.AssetUrl ) || ( Uri.TryCreate( update.AssetUrl, UriKind.Absolute, out var assetUri ) && assetUri.IsFile );
                if( string.IsNullOrWhiteSpace( update.Sha256Url ) ) {
                    if( !localPackage ) return (false, "这个版本没有发布校验文件 (.sha256)，为安全起见没有自动安装，请到 GitHub Releases 手动下载¦This release has no checksum (.sha256); not installed automatically, please download it from GitHub Releases");
                }
                else {
                    progress?.Invoke( "正在校验文件完整性 (SHA-256)…¦Verifying SHA-256 checksum…", 0.78f );
                    var expectedHash = await FetchExpectedSha256Async( update.Sha256Url, update.AssetName, ct ).ConfigureAwait( false );
                    if( string.IsNullOrEmpty( expectedHash ) ) {
                        return (false, "校验文件里找不到这个更新包的 SHA-256，没有安装¦The checksum file has no SHA-256 for this package; not installed");
                    }
                    var actualHash = ComputeSha256( zipPath );
                    if( !string.Equals( expectedHash, actualHash, StringComparison.OrdinalIgnoreCase ) ) {
                        return (false, $"更新包校验失败（SHA-256 不匹配）¦Checksum verification failed (expected {expectedHash[..12]}..., got {actualHash[..12]}...)");
                    }
                }

                // 3. Extract and locate payload root (handles zips with or without a single top-level folder)
                progress?.Invoke( "正在解压更新包…¦Extracting update package…", 0.85f );
                ZipFile.ExtractToDirectory( zipPath, stageDir, overwriteFiles: true );
                var payloadRoot = UnwrapSingleTopDir( stageDir );
                var hasGui = File.Exists( Path.Combine( payloadRoot, "XIV-VFXStudio.exe" ) ) || File.Exists( Path.Combine( payloadRoot, "app", "XIV-VFXStudio.exe" ) );
                var hasCli = File.Exists( Path.Combine( payloadRoot, "vfx.exe" ) ) || File.Exists( Path.Combine( payloadRoot, "app", "vfx.exe" ) );
                if( !hasGui && !hasCli ) {
                    return (false, "更新包结构无效：未找到 XIV-VFXStudio.exe 或 vfx.exe¦Invalid update archive: missing XIV-VFXStudio.exe / vfx.exe");
                }

                // 4. Write detached PowerShell script to wait for exit and atomically update GUI + CLI in the same install root
                progress?.Invoke( "正在准备应用更新…¦Preparing to apply update…", 0.95f );
                var scriptPath = Path.Combine( workRoot, "apply-update.ps1" );
                var relaunchExe = relaunchGui ? Path.Combine( install.InstallRoot, "XIV-VFXStudio.exe" ) : "";
                var script = BuildApplyScript( payloadRoot, install.InstallRoot, relaunchExe, Environment.ProcessId, workRoot );
                await File.WriteAllTextAsync( scriptPath, script, new UTF8Encoding( encoderShouldEmitUTF8Identifier: true ), ct ).ConfigureAwait( false );

                var psi = new ProcessStartInfo {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetTempPath(),
                };
                Process.Start( psi );

                progress?.Invoke( "更新已就绪，正在重启以完成安装…¦Update staged; restarting to apply…", 1f );
                return (true, $"更新 v{update.LatestVersion} 已下载，正在同时更新桌面端与 CLI…¦Update v{update.LatestVersion} ready; updating GUI & CLI together…");
            }
            catch( OperationCanceledException ) {
                throw;
            }
            catch( Exception e ) {
                return (false, $"自动更新失败：{e.Message}¦Auto-update failed: {e.Message}");
            }
        }

        /// <summary>Why the last update could not be applied (the updater script leaves a note), once; null when it went fine.</summary>
        public static string? TakeLastFailure() {
            var note = Path.Combine( StudioPaths.CacheRoot, "update-failed.txt" );
            try {
                if( !File.Exists( note ) ) return null;
                var text = File.ReadAllText( note ).Trim();
                File.Delete( note );
                return text;
            }
            catch { return null; }
        }

        public static void OpenReleasesPage( string? url = null ) {
            var target = string.IsNullOrWhiteSpace( url ) ? ReleasesPageUrl : url;
            try {
                Process.Start( new ProcessStartInfo { FileName = target, UseShellExecute = true } );
            }
            catch { }
        }

        public static bool IsNewerVersion( string candidate, string current ) {
            var cParts = ParseVersionParts( candidate );
            var curParts = ParseVersionParts( current );
            var max = Math.Max( cParts.Main.Length, curParts.Main.Length );
            for( var i = 0; i < max; i++ ) {
                var a = i < cParts.Main.Length ? cParts.Main[i] : 0;
                var b = i < curParts.Main.Length ? curParts.Main[i] : 0;
                if( a != b ) return a > b;
            }
            // Stable release is newer than prerelease of same numeric version (e.g., 0.4.0 > 0.4.0-beta.1)
            if( string.IsNullOrEmpty( cParts.Pre ) != string.IsNullOrEmpty( curParts.Pre ) ) {
                return string.IsNullOrEmpty( cParts.Pre );
            }
            return ComparePre( cParts.Pre, curParts.Pre ) > 0;
        }

        /// <summary>Part by part, numbers as numbers: beta.10 comes after beta.2, and rc.1.1 after rc.1.</summary>
        private static int ComparePre( string one, string two ) {
            string[] a = one.Split( '.' ), b = two.Split( '.' );
            for( var i = 0; i < Math.Min( a.Length, b.Length ); i++ ) {
                var (first, second) = (ulong.TryParse( a[i], out var m ), ulong.TryParse( b[i], out var n ));
                var order = first && second ? m.CompareTo( n ) : first != second ? ( first ? -1 : 1 ) : string.Compare( a[i], b[i], StringComparison.OrdinalIgnoreCase );
                if( order != 0 ) return order;
            }
            return a.Length.CompareTo( b.Length );
        }

        public static string NormalizeVersionString( string? raw ) {
            if( string.IsNullOrWhiteSpace( raw ) ) return "0.0.0";
            var s = raw.Trim();
            if( s.StartsWith( "v", StringComparison.OrdinalIgnoreCase ) ) s = s[1..];
            return s;
        }

        public static string FormatBytes( long bytes ) {
            if( bytes <= 0 ) return "0 B";
            if( bytes < 1024 ) return $"{bytes} B";
            if( bytes < 1024 * 1024 ) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / ( 1024.0 * 1024.0 ):F1} MB";
        }

        private static (int[] Main, string Pre) ParseVersionParts( string raw ) {
            var norm = NormalizeVersionString( raw ).Split( '+' )[0]; // what follows a + does not order versions
            var dash = norm.IndexOf( '-' );
            var mainStr = dash >= 0 ? norm[..dash] : norm;
            var pre = dash >= 0 ? norm[( dash + 1 )..] : "";
            var segs = mainStr.Split( '.', StringSplitOptions.RemoveEmptyEntries )
                .Select( s => int.TryParse( s, out var v ) ? v : 0 )
                .ToArray();
            return (segs.Length > 0 ? segs : new[] { 0 }, pre);
        }

        private static GitHubAsset? PickUnifiedAsset( List<GitHubAsset>? assets, bool preferNoRuntime ) {
            if( assets == null || assets.Count == 0 ) return null;
            var zips = assets.Where( a =>
                !string.IsNullOrWhiteSpace( a.Name )
                && a.Name.EndsWith( ".zip", StringComparison.OrdinalIgnoreCase )
                && !a.Name.Equals( "VfxStudio.zip", StringComparison.OrdinalIgnoreCase )
                && !a.Name.Equals( "ffxiv_vfx.zip", StringComparison.OrdinalIgnoreCase )
                && !a.Name.Contains( "blender", StringComparison.OrdinalIgnoreCase )
                && !a.Name.Contains( "dalamud", StringComparison.OrdinalIgnoreCase )
                && !a.Name.Contains( "plugin", StringComparison.OrdinalIgnoreCase )
            ).ToList();
            if( zips.Count == 0 ) return null;
            static bool IsNoRt( GitHubAsset a ) => a.Name.Contains( "no-runtime", StringComparison.OrdinalIgnoreCase );
            if( preferNoRuntime ) {
                return zips.FirstOrDefault( a => IsNoRt( a ) && a.Name.Contains( "win-x64", StringComparison.OrdinalIgnoreCase ) )
                    ?? zips.FirstOrDefault( IsNoRt )
                    ?? zips.FirstOrDefault( a => a.Name.Contains( "win-x64", StringComparison.OrdinalIgnoreCase ) )
                    ?? zips[0];
            }
            return zips.FirstOrDefault( a => !IsNoRt( a ) && a.Name.Contains( "win-x64", StringComparison.OrdinalIgnoreCase ) && !a.Name.Contains( "cli-only", StringComparison.OrdinalIgnoreCase ) )
                ?? zips.FirstOrDefault( a => !IsNoRt( a ) && a.Name.Contains( "Studio", StringComparison.OrdinalIgnoreCase ) )
                ?? zips.FirstOrDefault( a => !IsNoRt( a ) )
                ?? zips[0];
        }

        private static GitHubAsset? PickSha256Asset( List<GitHubAsset>? assets, string? zipName ) {
            if( assets == null || assets.Count == 0 ) return null;
            if( !string.IsNullOrEmpty( zipName ) ) {
                var exact = assets.FirstOrDefault( a => a.Name.Equals( zipName + ".sha256", StringComparison.OrdinalIgnoreCase ) );
                if( exact != null ) return exact;
            }
            return assets.FirstOrDefault( a => a.Name.Contains( "SHA256", StringComparison.OrdinalIgnoreCase ) );
        }

        private static async Task<string> FetchExpectedSha256Async( string shaUrl, string assetName, CancellationToken ct ) {
            string text;
            if( File.Exists( shaUrl ) ) {
                text = await File.ReadAllTextAsync( shaUrl, ct ).ConfigureAwait( false );
            }
            else if( Uri.TryCreate( shaUrl, UriKind.Absolute, out var uri ) && uri.IsFile ) {
                text = await File.ReadAllTextAsync( uri.LocalPath, ct ).ConfigureAwait( false );
            }
            else {
                using var http = CreateHttp( TimeSpan.FromSeconds( 10 ) );
                text = await http.GetStringAsync( shaUrl, ct ).ConfigureAwait( false );
            }

            foreach( var rawLine in text.Split( '\n', StringSplitOptions.RemoveEmptyEntries ) ) {
                var line = rawLine.Trim();
                if( line.Length < 64 ) continue;
                var parts = line.Split( new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries );
                if( parts.Length == 1 && parts[0].Length == 64 ) return parts[0];
                if( parts.Length >= 2 && parts[0].Length == 64 ) {
                    if( string.IsNullOrEmpty( assetName ) || parts[^1].EndsWith( assetName, StringComparison.OrdinalIgnoreCase ) ) {
                        return parts[0];
                    }
                }
            }
            return "";
        }

        private static string ComputeSha256( string filePath ) {
            using var fs = File.OpenRead( filePath );
            var hash = SHA256.HashData( fs );
            return Convert.ToHexString( hash ).ToLowerInvariant();
        }

        private static string UnwrapSingleTopDir( string dir ) {
            var files = Directory.GetFiles( dir );
            var subdirs = Directory.GetDirectories( dir );
            if( files.Length == 0 && subdirs.Length == 1 ) return subdirs[0];
            return dir;
        }

        /// <summary>The script that puts an unpacked package over an install once nothing in it runs. Public for the update check.</summary>
        public static string BuildApplyScript( string payloadRoot, string installRoot, string relaunchExe, int callerPid, string workRoot ) {
            static string Esc( string s ) => s.Replace( "'", "''" );
            return $$"""
                $ErrorActionPreference = 'Stop'
                $payload = '{{Esc( payloadRoot )}}'
                $target = '{{Esc( installRoot )}}'
                $relaunch = '{{Esc( relaunchExe )}}'
                $callerPid = {{callerPid}}
                $workRoot = '{{Esc( workRoot )}}'
                $logPath = Join-Path '{{Esc( StudioPaths.CacheRoot )}}' 'xiv-vfxstudio-update.log'

                function Write-Log([string]$msg) {
                    $ts = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
                    Add-Content -Path $logPath -Value "[$ts] $msg" -Encoding UTF8
                }

                try {
                    Write-Log "Starting unified update from '$payload' to '$target' (caller PID $callerPid)"

                    # Wait for caller process and any GUI/CLI processes under $target to exit
                    $targetPrefix = $target.TrimEnd('\', '/') + '\'
                    $deadline = (Get-Date).AddSeconds(120)
                    $blocking = @()
                    while ((Get-Date) -lt $deadline) {
                        $blocking = @()
                        $caller = Get-Process -Id $callerPid -ErrorAction SilentlyContinue
                        if ($caller) { $blocking += $caller }
                        foreach ($name in @('XIV-VFXStudio', 'FFXIV-VFX-Studio', 'vfx')) {
                            $procs = Get-Process -Name $name -ErrorAction SilentlyContinue
                            foreach ($p in $procs) {
                                try {
                                    $pPath = $p.MainModule.FileName
                                    if ($pPath -and $pPath.StartsWith($targetPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                                        $blocking += $p
                                    }
                                } catch {}
                            }
                        }
                        if ($blocking.Count -eq 0) { break }
                        Start-Sleep -Milliseconds 300
                    }

                    if ($blocking.Count -gt 0) {
                        # Still running after two minutes: replace nothing (the files are in use) and leave the install as it was
                        $names = ($blocking | ForEach-Object { "$($_.ProcessName) ($($_.Id))" }) -join ', '
                        throw "Still running after 120 s, update not applied: $names"
                    }

                    Start-Sleep -Milliseconds 400

                    # The program, its runtime and the launchers belong together: each is set aside before it is replaced,
                    # and if one cannot be replaced all of them go back
                    $aside = Join-Path $target 'update.old'
                    if (Test-Path $aside) { Remove-Item $aside -Recurse -Force }
                    New-Item -ItemType Directory -Path $aside -Force | Out-Null
                    $done = New-Object System.Collections.ArrayList
                    try {
                        foreach ($item in @(Get-ChildItem -LiteralPath $payload -Force)) {
                            $dest = Join-Path $target $item.Name
                            $kept = Join-Path $aside $item.Name
                            $whole = $item.Name -ieq 'app' -or $item.Name -ieq 'runtime'
                            $had = Test-Path -LiteralPath $dest
                            Write-Log "Updating $($item.Name)..."
                            if ($had) {
                                # app/ and runtime/ are replaced whole, so that no old DLL stays; in other folders the user's own files stay
                                if ($whole) { Move-Item -LiteralPath $dest -Destination $kept -Force }
                                else { Copy-Item -LiteralPath $dest -Destination $kept -Recurse -Force }
                            }
                            [void]$done.Add(@{ Source = $item.FullName; Dest = $dest; Kept = $kept; Had = $had; Whole = $whole })
                            if ($item.PSIsContainer -and $had -and -not $whole) { Copy-Item -Path (Join-Path $item.FullName '*') -Destination $dest -Recurse -Force }
                            else { Copy-Item -LiteralPath $item.FullName -Destination $dest -Recurse -Force }
                        }
                    } catch {
                        $why = $_
                        Write-Log "Failed, putting everything back: $why"
                        $left = @()
                        for ($i = $done.Count - 1; $i -ge 0; $i--) {
                            $step = $done[$i]
                            try {
                                if ($step.Whole -or -not $step.Had) {
                                    if (Test-Path -LiteralPath $step.Dest) { Remove-Item -LiteralPath $step.Dest -Recurse -Force }
                                    if ($step.Had) { Move-Item -LiteralPath $step.Kept -Destination $step.Dest -Force }
                                    continue
                                }
                                # File by file, only what did change: the one in use did not
                                foreach ($file in @(Get-ChildItem -LiteralPath $step.Source -Recurse -Force | Where-Object { -not $_.PSIsContainer }) + @(Get-Item -LiteralPath $step.Source -Force | Where-Object { -not $_.PSIsContainer })) {
                                    $rest = $file.FullName.Substring($step.Source.Length)
                                    $now = $step.Dest + $rest
                                    $was = $step.Kept + $rest
                                    if (-not (Test-Path -LiteralPath $was)) { if (Test-Path -LiteralPath $now) { Remove-Item -LiteralPath $now -Force } }
                                    elseif (-not (Test-Path -LiteralPath $now) -or (Get-FileHash -LiteralPath $now).Hash -ne (Get-FileHash -LiteralPath $was).Hash) { Copy-Item -LiteralPath $was -Destination $now -Force }
                                }
                            } catch { $left += $step.Dest; Write-Log "Could not put back $($step.Dest): $_" }
                        }
                        if ($left.Count -gt 0) { throw "$why (not put back: $($left -join ', '); the old files are in $aside)" }
                        Remove-Item $aside -Recurse -Force -ErrorAction SilentlyContinue
                        throw $why
                    }
                    Remove-Item $aside -Recurse -Force -ErrorAction SilentlyContinue

                    Write-Log "Update applied successfully."
                    if ($relaunch -and (Test-Path $relaunch)) {
                        Write-Log "Relaunching $relaunch"
                        Start-Process -FilePath $relaunch -WorkingDirectory $target
                    }
                }
                catch {
                    Write-Log "ERROR: $_"
                    try { Set-Content -Path (Join-Path '{{Esc( StudioPaths.CacheRoot )}}' 'update-failed.txt') -Value "$_" -Encoding UTF8 } catch {}
                }
                finally {
                    try {
                        Start-Sleep -Seconds 1
                        if (Test-Path $workRoot) { Remove-Item -Path $workRoot -Recurse -Force -ErrorAction SilentlyContinue }
                    } catch {}
                }
                """;
        }

        private static UpdateCheckResult BuildResultFromState( StateFile state, bool fromCache ) {
            var current = CurrentVersion;
            var latest = NormalizeVersionString( state.LatestVersion );
            var isNewer = IsNewerVersion( latest, current );
            var isIgnored = isNewer && string.Equals( NormalizeVersionString( state.IgnoredVersion ), latest, StringComparison.OrdinalIgnoreCase );
            return new UpdateCheckResult {
                Status = isNewer ? UpdateStatus.UpdateAvailable : UpdateStatus.UpToDate,
                CurrentVersion = current,
                LatestVersion = latest,
                ReleaseName = state.ReleaseName,
                ReleaseUrl = string.IsNullOrWhiteSpace( state.ReleaseUrl ) ? ReleasesPageUrl : state.ReleaseUrl,
                ReleaseNotes = state.ReleaseNotes,
                AssetName = state.AssetName,
                AssetUrl = state.AssetUrl,
                AssetSize = state.AssetSize,
                Sha256Url = state.Sha256Url,
                PublishedAt = state.PublishedAt,
                FromCache = fromCache,
                IsIgnored = isIgnored,
            };
        }

        private static StateFile LoadState() {
            try {
                if( File.Exists( StatePath ) ) {
                    return JsonSerializer.Deserialize<StateFile>( File.ReadAllText( StatePath ), JsonOpts ) ?? new StateFile();
                }
            }
            catch { }
            return new StateFile();
        }

        private static void SaveState( StateFile state ) {
            try {
                Directory.CreateDirectory( ConfigDir );
                File.WriteAllText( StatePath, JsonSerializer.Serialize( state, JsonOpts ) );
            }
            catch { }
        }
    }
}
