//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

namespace NosCore.GameObject.Services.BattleService.Model;

// 武器與防具的 PvP 專用殼屬性。抗性減少以負值存放，與 Type 14 效果一致。
public readonly record struct PvpShellStats(
    int EnemyDefenceReduction = 0,
    int EnemyFireResistance = 0,
    int EnemyWaterResistance = 0,
    int EnemyLightResistance = 0,
    int EnemyDarkResistance = 0,
    bool AlwaysHits = false,
    int MpDrain = 0,
    bool IgnoresFireResistance = false,
    bool IgnoresWaterResistance = false,
    bool IgnoresLightResistance = false,
    bool IgnoresDarkResistance = false,
    int OccasionalDamagePercent = 0,
    int PvpDodgeMelee = 0,
    int PvpDodgeRanged = 0,
    int PvpDodgeMagic = 0,
    int PvpDodgeAll = 0,
    bool PvpProtectMp = false);
