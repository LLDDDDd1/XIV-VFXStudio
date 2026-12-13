using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace VfxStudio;

/// <summary>
/// Poses the character in group pose from the editor, through the Brio plugin's public IPC (only its call names are used;
/// Brio itself does the posing). Brio poses only in group pose, so that is where this works.
/// </summary>
internal sealed class BrioPose( IDalamudPluginInterface dalamud, ITargetManager targets, IClientState client ) {
    /// <summary>Who gets the pose: the one chosen in group pose, else the first Brio knows, else the player's group-pose copy.</summary>
    private IGameObject Actor() {
        if( targets.GPoseTarget is { } chosen ) return chosen;
        try {
            if( dalamud.GetIpcSubscriber<IGameObject[]?>( "Brio.Actor.GetAll" ).InvokeFunc() is { Length: > 0 } all ) return all[0];
        }
        catch { }
        throw new InvalidOperationException( client.IsGPosing
            ? "在集体动作里选中要摆姿势的角色 / choose a character in group pose"
            : "请先进入集体动作（/gpose），Brio 只在集体动作里摆姿势 / enter group pose first: Brio poses only there" );
    }

    private void CheckBrio() {
        try {
            var (major, _) = dalamud.GetIpcSubscriber<(int, int)>( "Brio.ApiVersion" ).InvokeFunc();
            if( major < 2 ) throw new InvalidOperationException( $"Brio 版本太旧（接口 {major}），请更新 / Brio is too old (API {major}), update it" );
        }
        catch( Exception e ) when( e is not InvalidOperationException { Message: var m } || !m.StartsWith( "Brio" ) ) {
            throw new InvalidOperationException( "没有找到 Brio 插件，请先安装并启用 / Brio is not installed or not enabled" );
        }
    }

    /// <summary>A Brio .pose (as text) onto the character.</summary>
    public string Apply( string json ) {
        CheckBrio();
        var actor = Actor();
        bool done;
        try { done = dalamud.GetIpcSubscriber<IGameObject, string, bool, bool>( "Brio.Actor.Pose.LoadFromJson" ).InvokeFunc( actor, json, false ); }
        catch( Exception e ) when( e.GetType().Name.Contains( "TypeMismatch" ) ) {
            // Older or newer Brio with the two last arguments the other way round
            done = dalamud.GetIpcSubscriber<IGameObject, bool, string, bool>( "Brio.Actor.Pose.LoadFromJson" ).InvokeFunc( actor, false, json );
        }
        if( !done ) throw new InvalidOperationException( "Brio 没有接受这个姿势（不在集体动作中，或角色不能摆姿势）/ Brio did not take the pose" );
        return $"posed {actor.Name}";
    }

    /// <summary>Brio's reset: the character as it was before posing.</summary>
    public string Release() {
        CheckBrio();
        var actor = Actor();
        dalamud.GetIpcSubscriber<IGameObject, bool, bool>( "Brio.Actor.Pose.Reset" ).InvokeFunc( actor, false );
        return $"released {actor.Name}";
    }
}
