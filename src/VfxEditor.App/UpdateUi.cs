using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Non-blocking GitHub Releases update checker and unified GUI+CLI self-update modal for the desktop app.
/// </summary>
internal sealed class UpdateUi {
    private readonly Action<string> Notify;
    private readonly Action RequestQuit;
    private readonly object Sync = new();

    private UpdateCheckResult Result = UpdateService.GetCachedResult();
    private bool Checking;
    private bool Updating;
    private float UpdateProgress;
    private string UpdateStatusText = "";
    private string UpdateError = "";
    private bool ModalOpen;
    private bool StartedAutoCheck;

    public UpdateUi( Action<string> notify, Action requestQuit ) {
        Notify = notify;
        RequestQuit = requestQuit;
    }

    public bool HasVisibleBadge {
        get {
            lock( Sync ) return Result.HasUpdate && !Result.IsIgnored;
        }
    }

    public string LatestVersion {
        get {
            lock( Sync ) return Result.LatestVersion;
        }
    }

    public void StartAutoCheck() {
        if( StartedAutoCheck ) return;
        StartedAutoCheck = true;
        if( UpdateService.TakeLastFailure() is { } failed )
            Notify( $"上次的更新没有装上，程序还是原来的版本：{failed}¦The last update was not applied; this is still the previous version: {failed}" );
        if( !UpdateService.AutoCheckEnabled ) return;
        _ = RunCheckAsync( force: false, openModalOnResult: false );
    }

    public void OpenAndCheck( bool force = true ) {
        ModalOpen = true;
        _ = RunCheckAsync( force, openModalOnResult: true );
    }

    public void OpenModal() => ModalOpen = true;

    private async Task RunCheckAsync( bool force, bool openModalOnResult ) {
        lock( Sync ) {
            if( Checking ) return;
            Checking = true;
            UpdateError = "";
        }
        try {
            var res = await UpdateService.CheckForUpdatesAsync( force ).ConfigureAwait( false );
            lock( Sync ) {
                Result = res;
                Checking = false;
            }
            if( openModalOnResult ) ModalOpen = true;
            if( !openModalOnResult && res.HasUpdate && !res.IsIgnored && !res.FromCache ) {
                Notify( $"发现新版本 v{res.LatestVersion}（点击顶栏按钮可一键更新桌面端与 CLI）¦Update v{res.LatestVersion} available (click the top bar badge to update GUI & CLI)" );
            }
        }
        catch( Exception e ) {
            lock( Sync ) {
                Result = new UpdateCheckResult {
                    Status = UpdateStatus.Error,
                    CurrentVersion = UpdateService.CurrentVersion,
                    ReleaseUrl = UpdateService.ReleasesPageUrl,
                    ErrorMessage = e.Message,
                };
                Checking = false;
            }
        }
    }

    private void StartSelfUpdate( UpdateCheckResult target ) {
        lock( Sync ) {
            if( Updating ) return;
            Updating = true;
            UpdateProgress = 0.02f;
            UpdateStatusText = "正在启动更新…¦Starting update…";
            UpdateError = "";
        }

        _ = Task.Run( async () => {
            var (ok, msg) = await UpdateService.DownloadAndApplyUpdateAsync(
                target,
                relaunchGui: true,
                progress: ( text, frac ) => {
                    lock( Sync ) {
                        UpdateStatusText = text;
                        UpdateProgress = frac;
                    }
                } ).ConfigureAwait( false );

            if( ok ) {
                Notify( msg );
                await Task.Delay( 300 ).ConfigureAwait( false );
                RequestQuit();
            }
            else {
                lock( Sync ) {
                    Updating = false;
                    UpdateError = msg;
                }
            }
        } );
    }

    /// <summary>Draws a compact pill in the top bar right zone when an unignored update is available.</summary>
    public float BadgeWidth( float scale ) {
        if( !HasVisibleBadge ) return 0;
        var label = $"{FontAwesomeIcon.ArrowUp.ToIconString()} v{LatestVersion}";
        return ImGui.CalcTextSize( label ).X + 18 * scale;
    }

    public void DrawTopBarBadge( float scale ) {
        if( !HasVisibleBadge ) return;
        var label = $"{FontAwesomeIcon.ArrowUp.ToIconString()} v{LatestVersion}###topUpdateBadge";
        ImGui.PushStyleColor( ImGuiCol.Button, new Vector4( 0.14f, 0.34f, 0.22f, 1f ) );
        ImGui.PushStyleColor( ImGuiCol.ButtonHovered, new Vector4( 0.19f, 0.46f, 0.30f, 1f ) );
        ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 0.72f, 0.98f, 0.80f, 1f ) );
        if( ImGui.Button( label ) ) ModalOpen = true;
        ImGui.PopStyleColor( 3 );
        if( ImGui.IsItemHovered() ) {
            Gui.SetTooltip( $"发现新版本 v{LatestVersion}（当前 v{UpdateService.CurrentVersion}），点击查看并更新桌面端与 CLI¦Update v{LatestVersion} available (current v{UpdateService.CurrentVersion}) — click to update GUI & CLI" );
        }
    }

    /// <summary>Draws a compact version & update pill inside the Start Page footer.</summary>
    public void DrawStartPagePill( float scale ) {
        UpdateCheckResult snap;
        bool checking;
        lock( Sync ) {
            snap = Result;
            checking = Checking;
        }
        var hasUpdate = snap.HasUpdate && !snap.IsIgnored;
        if( hasUpdate ) {
            ImGui.PushStyleColor( ImGuiCol.Button, new Vector4( 0.14f, 0.32f, 0.20f, 1f ) );
            ImGui.PushStyleColor( ImGuiCol.ButtonHovered, new Vector4( 0.18f, 0.44f, 0.28f, 1f ) );
            ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 0.66f, 0.96f, 0.76f, 1f ) );
            if( ImGui.SmallButton( $"{FontAwesomeIcon.ArrowUp.ToIconString()} {Gui.T( $"新版本 v{snap.LatestVersion}¦Update v{snap.LatestVersion}" )}##StartUpd" ) ) ModalOpen = true;
            ImGui.PopStyleColor( 3 );
        }
        else {
            ImGui.PushStyleColor( ImGuiCol.Button, new Vector4( 0.16f, 0.16f, 0.19f, 1f ) );
            ImGui.PushStyleColor( ImGuiCol.ButtonHovered, new Vector4( 0.22f, 0.22f, 0.26f, 1f ) );
            ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 0.72f, 0.72f, 0.78f, 1f ) );
            var text = checking
                ? Gui.T( "检查更新中…¦Checking…" )
                : $"v{UpdateService.CurrentVersion} · {Gui.T( "检查更新¦Check Updates" )}";
            if( ImGui.SmallButton( $"{text}##StartUpd" ) ) OpenAndCheck( force: true );
            ImGui.PopStyleColor( 3 );
        }
        if( ImGui.IsItemHovered() ) {
            Gui.SetTooltip( "检查 GitHub Releases 最新版本（桌面端与 CLI 同目录同步更新）¦Check GitHub Releases (updates GUI & CLI together)" );
        }
    }

    public void DrawModal() {
        if( !ModalOpen ) return;

        UpdateCheckResult snap;
        bool checking, updating;
        float prog;
        string statusTxt, errTxt;
        lock( Sync ) {
            snap = Result;
            checking = Checking;
            updating = Updating;
            prog = UpdateProgress;
            statusTxt = UpdateStatusText;
            errTxt = UpdateError;
        }

        var install = UpdateService.DetectInstall();
        var scale = ImGuiHelpers.GlobalScale;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowSize( new Vector2( 580, 420 ) * scale, ImGuiCond.Appearing );
        ImGui.SetNextWindowPos( vp.WorkPos + vp.WorkSize * 0.5f, ImGuiCond.Appearing, new Vector2( 0.5f ) );

        var open = true;
        if( Gui.Begin( "软件更新¦Software Update###VfxStudioUpdateModal", ref open, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking ) ) {
            // Header with brand icon + version
            var p0 = ImGui.GetCursorScreenPos();
            var iconSz = 30 * scale;
            StartPage.DrawBrandIcon( ImGui.GetWindowDrawList(), p0, iconSz );
            ImGui.SetCursorScreenPos( p0 + new Vector2( iconSz + 10 * scale, 0 ) );
            ImGui.BeginGroup();
            Gui.TextUnformatted( $"XIV-VFXStudio  v{UpdateService.CurrentVersion}" );
            Gui.TextDisabled( $"GitHub: {UpdateService.Repository}" );
            ImGui.EndGroup();
            ImGui.Dummy( new Vector2( 0, 4 * scale ) );
            ImGui.Separator();
            ImGui.Spacing();

            // Status summary
            if( checking ) {
                Gui.TextColored( new Vector4( 0.62f, 0.80f, 1f, 1f ), $"{FontAwesomeIcon.Sync.ToIconString()}  正在连接 GitHub 检查最新版本…¦{FontAwesomeIcon.Sync.ToIconString()}  Checking GitHub Releases…" );
            }
            else if( snap.Status == UpdateStatus.UpdateAvailable ) {
                Gui.TextColored( new Vector4( 0.54f, 0.92f, 0.66f, 1f ),
                    $"{FontAwesomeIcon.ArrowCircleUp.ToIconString()}  发现新版本：v{snap.LatestVersion}（当前 v{snap.CurrentVersion}）¦{FontAwesomeIcon.ArrowCircleUp.ToIconString()}  New version available: v{snap.LatestVersion} (current v{snap.CurrentVersion})" );
                var sizeText = snap.AssetSize > 0 ? $"  ·  {UpdateService.FormatBytes( snap.AssetSize )}" : "";
                Gui.TextDisabled( $"更新将同步升级同一目录下的桌面端（XIV-VFXStudio.exe）与命令行（vfx.exe）{sizeText}¦Updates both GUI (XIV-VFXStudio.exe) and CLI (vfx.exe) in the same folder{sizeText}" );
            }
            else if( snap.Status == UpdateStatus.UpToDate ) {
                Gui.TextColored( new Vector4( 0.54f, 0.92f, 0.66f, 1f ),
                    $"{FontAwesomeIcon.CheckCircle.ToIconString()}  当前已是最新版本（v{snap.CurrentVersion}）¦{FontAwesomeIcon.CheckCircle.ToIconString()}  You are up to date (v{snap.CurrentVersion})" );
            }
            else if( snap.Status == UpdateStatus.NoReleaseYet ) {
                Gui.TextDisabled( $"GitHub 仓库暂无已发布的正式 Release（当前版本 v{snap.CurrentVersion}）¦No published GitHub Release found yet (current v{snap.CurrentVersion})" );
            }
            else if( snap.Status == UpdateStatus.Error ) {
                Gui.TextColored( new Vector4( 0.96f, 0.52f, 0.48f, 1f ), $"检查更新失败：{Gui.T( snap.ErrorMessage )}¦Update check failed: {Gui.T( snap.ErrorMessage )}" );
            }

            if( !string.IsNullOrEmpty( errTxt ) ) {
                ImGui.Spacing();
                Gui.TextColored( new Vector4( 0.96f, 0.52f, 0.48f, 1f ), errTxt );
            }

            // Release notes area
            ImGui.Spacing();
            var notesH = MathF.Max( 120 * scale, ImGui.GetContentRegionAvail().Y - ( updating ? 96 : 68 ) * scale );
            ImGui.BeginChild( "##UpdateNotes", new Vector2( 0, notesH ), ImGuiChildFlags.Borders );
            if( !string.IsNullOrWhiteSpace( snap.ReleaseNotes ) ) {
                ImGui.TextWrapped( snap.ReleaseNotes );
            }
            else {
                Gui.TextDisabled( "暂无更新日志说明。¦No release notes provided." );
            }
            ImGui.EndChild();

            if( updating ) {
                ImGui.Spacing();
                ImGui.ProgressBar( prog, new Vector2( -1, 0 ), Gui.T( statusTxt ) );
            }

            ImGui.Spacing();
            var autoCheck = UpdateService.AutoCheckEnabled;
            if( ImGui.Checkbox( Gui.T( "启动时自动检查更新（每 24 小时一次）¦Auto-check for updates on launch (every 24h)" ), ref autoCheck ) ) {
                UpdateService.AutoCheckEnabled = autoCheck;
            }

            ImGui.Spacing();
            ImGui.BeginDisabled( updating );

            if( snap.HasUpdate && snap.CanAutoDownload && install.CanSelfUpdate ) {
                ImGui.PushStyleColor( ImGuiCol.Button, Gui.Accent );
                ImGui.PushStyleColor( ImGuiCol.ButtonHovered, Gui.AeBlueActive );
                if( ImGui.Button( Gui.T( "一键更新并重启（GUI + CLI）¦Update & Restart (GUI + CLI)" ) ) ) {
                    StartSelfUpdate( snap );
                }
                ImGui.PopStyleColor( 2 );
                ImGui.SameLine();
            }

            if( snap.HasUpdate || snap.Status is UpdateStatus.UpToDate or UpdateStatus.NoReleaseYet or UpdateStatus.Error ) {
                if( ImGui.Button( Gui.T( "打开 GitHub 发布页¦Open GitHub Releases" ) ) ) {
                    UpdateService.OpenReleasesPage( snap.ReleaseUrl );
                }
                ImGui.SameLine();
            }

            if( snap.HasUpdate && !snap.IsIgnored ) {
                if( ImGui.Button( Gui.T( "跳过此版本¦Skip Version" ) ) ) {
                    UpdateService.IgnoreVersion( snap.LatestVersion );
                    lock( Sync ) Result = UpdateService.GetCachedResult();
                    open = false;
                }
                ImGui.SameLine();
            }

            if( !checking && ImGui.Button( Gui.T( "重新检查¦Check Again" ) ) ) {
                _ = RunCheckAsync( force: true, openModalOnResult: true );
            }
            ImGui.SameLine();
            if( ImGui.Button( Gui.T( "关闭¦Close" ) ) || ( !updating && ImGui.IsKeyPressed( ImGuiKey.Escape ) ) ) open = false;

            ImGui.EndDisabled();

            if( install.IsDevBuild && snap.HasUpdate ) {
                ImGui.Spacing();
                Gui.TextDisabled( "提示：当前从开发构建目录运行，请点击「打开 GitHub 发布页」下载正式发行包。¦Note: Running from a dev build folder; use Open GitHub Releases to download the packaged build." );
            }
        }
        ImGui.End();
        if( !open && !updating ) ModalOpen = false;
    }
}
