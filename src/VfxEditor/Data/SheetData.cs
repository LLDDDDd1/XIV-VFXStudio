using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace VfxEditor.Data {
    public static class SheetData {
        // ==== UI COLORS =====

        private static bool UiColorsInitialized = false;
        public static readonly Dictionary<uint, Vector4> UiColors = [];

        public static void InitUiColors() {
            if( UiColorsInitialized || Dalamud.DataManager == null ) return;
            UiColorsInitialized = true; // tried once: a sheet that fails to load is not read again every frame
            try {
                foreach( var item in Dalamud.DataManager.GetExcelSheet<UIColor>() ) {
                    var bytes = BitConverter.GetBytes( item.Dark );
                    UiColors[item.RowId] = new( bytes[3] / 255f, bytes[2] / 255f, bytes[1] / 255f, bytes[0] / 255f );
                }
            }
            catch( Exception e ) { Dalamud.Error( e, "Could not load optional UIColor sheet" ); }
        }

        // ==== WEAPON TIMELINES ====

        private static bool WeaponTimelinesInitialized = false;
        public static readonly Dictionary<ushort, string> WeaponTimelines = [];

        public static void InitWeaponTimelines() {
            if( WeaponTimelinesInitialized || Dalamud.DataManager == null ) return;
            WeaponTimelinesInitialized = true; // tried once: a sheet that fails to load is not read again every frame
            try {
                foreach( var item in Dalamud.DataManager.GetExcelSheet<WeaponTimeline>() ) {
                    WeaponTimelines[( ushort )item.RowId] = item.File.ToString();
                }
            }
            catch( Exception e ) { Dalamud.Error( e, "Could not load optional WeaponTimeline sheet" ); }
        }

        // ==== MOTION TIMELINES ====

        private static bool MotionTimelinesInitialized = false;
        public static readonly Dictionary<string, MotionTimelineData> MotionTimelines = [];

        public struct MotionTimelineData {
            public int Group;
            public bool Loop;
            public bool Blink;
            public bool Lip;
        }

        public static void InitMotionTimelines() {
            if( MotionTimelinesInitialized || Dalamud.DataManager == null ) return;
            MotionTimelinesInitialized = true; // tried once: a sheet that fails to load is not read again every frame
            try {
                foreach( var item in Dalamud.DataManager.GetExcelSheet<MotionTimeline>() ) {
                    MotionTimelines[item.Filename.ToString()] = new MotionTimelineData() {
                        Group = item.BlendGroup,
                        Loop = item.IsLoop,
                        Blink = item.IsBlinkEnable,
                        Lip = item.IsLipEnable
                    };
                }
            }
            catch( Exception e ) { Dalamud.Error( e, "Could not load optional MotionTimeline sheet" ); }
        }
    }
}
