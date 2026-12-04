using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.AvfxFormat;
using VfxEditor.FileManager;
using VfxEditor.Standalone.Preview;
using VfxEditor.TmbFormat;
using VfxEditor.Utils;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Checks on files bound for the game. Errors stop an export: the file does not read back, points at something that is
    /// not there, or holds a setting known to crash the game (the community's avfx notes list them). Rules were tried on the
    /// game's own effects, so what fails here does not occur there.
    /// </summary>
    public static class ModChecks {
        public sealed record Issue( bool Error, string Path, string Message );

        private static readonly string[] Roots = ["chara/", "vfx/", "ui/", "sound/", "bg/", "bgcommon/", "common/", "cut/", "shader/", "music/"];

        /// <summary>Checks one file. <paramref name="exists"/> says whether a game path resolves once the mod is installed.</summary>
        public static List<Issue> Check( string gamePath, byte[] data, Func<string, bool> exists ) {
            var issues = new List<Issue>();
            void Error( string m ) => issues.Add( new( true, gamePath, m ) );
            void Warn( string m ) => issues.Add( new( false, gamePath, m ) );
            if( !Roots.Any( r => gamePath.StartsWith( r, StringComparison.Ordinal ) ) ) Error( "路径开头不是游戏目录（特效应以 vfx/ 或 chara/ 开头）/ not a game path" );
            if( data.Length == 0 ) { Error( "文件是空的 / empty file" ); return issues; }
            if( Path.GetExtension( gamePath ) is ".atex" or ".tex" ) {
                int width = BitConverter.ToUInt16( data, 8 ), height = BitConverter.ToUInt16( data, 10 );
                if( data.Length < 80 || width == 0 || height == 0 ) Error( "不是有效的贴图 / not a texture" );
                else if( ( width & ( width - 1 ) ) != 0 || ( height & ( height - 1 ) ) != 0 ) Warn( $"贴图尺寸 {width}×{height} 不是 2 的幂，粒子可能偶尔不显示 / not a power of two" );
            }
            if( FormatRegistry.Get( gamePath ) == null ) return issues;

            FileManagerFile file;
            try { file = FormatRegistry.Parse( data, gamePath, verify: true ); }
            catch( Exception e ) { Error( $"读不回来 does not read back: {e.Message}" ); return issues; }
            try {
                if( file.Verified == VerifiedStatus.ERROR ) Error( "回读校验失败 / read-back check failed" );
                foreach( var path in References( file ).Distinct() )
                    if( !exists( path ) ) Warn( $"引用的文件不存在 missing: {path}" );
                if( file is AvfxFile avfx ) CheckEffect( avfx.Main, Error, Warn );
            }
            finally { file.Dispose(); }
            return issues;
        }

        /// <summary>Game paths a file uses: an effect's textures and sounds, a timeline's effects and sounds.</summary>
        public static IEnumerable<string> References( FileManagerFile file ) {
            static string Clean( string path ) => path?.Trim( ( char )0, ' ' ).ToLowerInvariant() ?? "";
            var paths = file switch {
                AvfxFile avfx => avfx.Main.Textures.Select( t => t.Path.Value ).Concat( avfx.Main.Emitters.Where( e => e.Sound.IsAssigned() ).Select( e => e.Sound.Value ) ),
                TmbFile tmb => tmb.AllEntries.Select( e => SkillTimeline.Value<string>( e, "Path", "" ) ),
                _ => [],
            };
            return paths.Select( Clean ).Where( p => p.Contains( '/' ) && Path.GetExtension( p ).Length > 1 );
        }

        private static void CheckEffect( AvfxMain main, Action<string> error, Action<string> warn ) {
            for( var i = 0; i < main.Particles.Count; i++ ) {
                var node = main.Particles[i];
                var name = $"粒子 particle {i}";
                var kind = AvfxRuntime.KindOf( node );
                void Crash( string m ) => error( $"{name}: {m}，游戏会崩溃 / crashes the game" );
                if( node.SimpleAnimEnable.On() ) {
                    var s = node.Simple;
                    if( kind is not (ParticleType.Powder or ParticleType.Line) ) Crash( $"{kind} 类型不能使用简单动画 simple animation" );
                    else {
                        if( s.BlockNum.Value < 1 ) Crash( "块编号 Block Number 小于 1" );
                        if( s.CreateIntervalCount.Value < 1 ) Crash( "生成间隔数量 Create Interval Count 小于 1" );
                        if( s.UvCellU.Value < 1 || s.UvCellV.Value < 1 ) Crash( "UV 单元 UV Cell 小于 1" );
                        var model = s.InjectionModelIdx.Value;
                        if( s.InjectionPositionType.Value == 1 && ( model < 0 || model >= main.Models.Count || main.Models[model].AllEmitVertexes.Count == 0 ) ) Crash( "注入模型没有发射点 injection model has no emitter vertices" );
                    }
                }
                switch( node.GetData() ) {
                    case AvfxParticleDataPolygon polygon when CurveEval.Has( polygon.Count ) && polygon.Count.Keys.Any( k => k.Data.Value.Z < 1 ): Crash( "多边形数量 Count 小于 1" ); break;
                    case AvfxParticleDataDisc disc when disc.PartsCount.Value < 1: Crash( "部件数量 Parts Count 小于 1" ); break;
                    case AvfxParticleDataPolyline line when line.PointCount.Value < 1: Crash( "点数量 Point Count 小于 1" ); break;
                    case AvfxParticleDataModelSkin skin when !skin.FresnelRotation.IsAssigned(): Crash( "菲涅尔旋转 Fresnel Rotation 未启用" ); break;
                    case AvfxParticleDataModelSkin skin when !skin.UVPD.IsAssigned(): Crash( "UV 点密度 UV Point Density 未启用" ); break;
                    case AvfxParticleDataModel model:
                        foreach( var index in model.ModelIdx.GetItems() ) if( index >= main.Models.Count && index < 128 ) warn( $"{name}: 模型 {index} 不存在 / no such model" );
                        break;
                }
                // Layers may leave their texture out on purpose (-1, stored as 255), which hides the particle.
                foreach( var (on, texture) in new[] { (node.TC1.Enabled, node.TC1.TextureIdx), (node.TC2.Enabled, node.TC2.TextureIdx), (node.TC3.Enabled, node.TC3.TextureIdx), (node.TC4.Enabled, node.TC4.TextureIdx) } )
                    if( on.On() && texture.IsAssigned() && texture.Value >= main.Textures.Count && texture.Value < 128 ) warn( $"{name}: 贴图 {texture.Value} 不存在 / no such texture" );
            }
            for( var i = 0; i < main.Models.Count; i++ ) if( main.Models[i].Indexes.Indexes.Count > 21845 ) error( $"模型 model {i}: {main.Models[i].Indexes.Indexes.Count} 个三角面，上限 21845 / too many triangles" );
            for( var i = 0; i < main.Emitters.Count; i++ ) {
                foreach( var item in main.Emitters[i].Particles.Where( x => x.Enabled.On() && x.TargetIdx.Value >= main.Particles.Count ) ) error( $"发射器 emitter {i}: 粒子 {item.TargetIdx.Value} 不存在 / no such particle" );
                foreach( var item in main.Emitters[i].Emitters.Where( x => x.Enabled.On() && x.TargetIdx.Value >= main.Emitters.Count ) ) error( $"发射器 emitter {i}: 发射器 {item.TargetIdx.Value} 不存在 / no such emitter" );
            }
            if( main.Effectors.Any( e => SkillTimeline.Value( e, "Type", EffectorType.PointLight ) == EffectorType.BlackHole ) ) error( "黑洞效果器会让游戏崩溃 / the BlackHole effector crashes the game" );
        }
    }
}
