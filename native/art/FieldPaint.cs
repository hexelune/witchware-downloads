using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static void Draw() {
        if(name.StartsWith("energy_character_")){ PartnerBadge(); return; }
        if(name=="ammo_bg"){ AmmoGlass(); return; }
        if(name=="ammo_energy_clip"||name=="energy_shield"){ MagazineChain(name=="ammo_energy_clip"); return; }
        if(name=="energy_shield_vehicules"){ TransportMeters(); return; }
        if(name.StartsWith("energy_steering_")){ Steering(); return; }
        if(name=="energy_trans_bg"){ TranslucentBadge(); return; }
        if(name=="rkt_hud"){ TargetLock(); return; }
        if(name=="reload_button_bg"){ ReloadBase(); return; }
        if(name.StartsWith("ammo_icon")){ Ammo(); return; }
        if(name=="energy_font_numbers"){ AmmoDigits(); return; }
        if(name=="wheel_weapons_icons"){ Weapons(false); return; }
        if(name=="wheel_coopmove_icons"){ Weapons(true); return; }
        if(name.StartsWith("reticules")){ Reticle(); return; }
        if(name=="font_metrics"||name=="font_numbers"){ LCDText(); return; }
        if(name=="cross_middle"||name=="cross02_c"||name=="cross04_c"||name=="add_counterx"){ Scope(); return; }
        if(name.StartsWith("aggrometer_dial_")){ AggroGauge(); return; }
        if(name=="aggrometer_needle"){ AggroPin(); return; }
        if(name.StartsWith("aggrometer_icon_")){ AggroBadge(); return; }
        if(name=="energy_rip"){ EnergySkull(); return; }
        if(name.StartsWith("aggrometer_skull")){ MeterSkull(); return; }
        if(name=="hud_damage_bar"||name.StartsWith("dmgind_")){ Damage(); return; }
        if(name.StartsWith("archetypes")){ Ranks(); return; }
        if(name.StartsWith("energy_")){ Energy(); return; }
        if(name.StartsWith("grenade_")){ GrenadeWarning(); return; }
        if(name.StartsWith("gpsicons_")){ Waypoint(); return; }
        if(name.StartsWith("gps_locator_")||name=="gps_arrow"){ GpsSignal(); return; }
        if(name=="gps_marker_skull"){ MapSkull(); return; }
        if(name.StartsWith("partner_screen_cam_full")){ PartnerCamera(); return; }
        if(name=="wheel_parachute_icons"){ ChuteWheel(); return; }
        if(name=="wheel_rope_icons"){ RopeWheel(); return; }
        if(name.StartsWith("wheel_orders_")||name=="wheel_bg_name"||name=="wheel_needle01"){ RetainOrder(); return; }
        if(name.StartsWith("wheel_weapons_frontmount")){ Attachment(name.EndsWith("_bg")); return; }
        if(name=="wheel_weapons_icons_sel"){ SelectedWheel(); return; }
        if(name.StartsWith("coop_call")||name.StartsWith("wheel_coop_icons")){ Cooperation(); return; }
        if(name.StartsWith("sniper0")){ GlassMark(); return; }
        if(name.StartsWith("add_bar")||name.StartsWith("add_4")||name=="cross04_targetquality"||name=="cross01_yt"){ GlassExtras(); return; }
        if(name.StartsWith("black_board_")){ BriefingFrame(); return; }
        if(name=="aggrometer_rios"||name=="aggrometer_salem"||name=="aggrometer_players"){ Profiles(); return; }
        if(name=="action_menu_bg"){ ActionBase(); return; }
        if(name=="minigame_arrow"){ Tap(); return; }
        if(name=="minigame_button_bg_press"){ Tap(); return; }
        if(name=="mobjectives_arrow"){ MissionButton(); return; }
        if(name=="coin"){ Medal(); return; }
        if(name=="body_count_bg"){ Takedowns(); return; }
        if(name=="hud_objective_strike"){ ObjectiveStroke(); return; }
        throw new FormatException("No drawing for "+name);
    }
}
