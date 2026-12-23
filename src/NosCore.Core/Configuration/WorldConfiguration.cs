//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Data.Enumerations;
using NosCore.Shared.Configuration;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace NosCore.Core.Configuration
{
    public class WorldConfiguration : ServerConfiguration
    {
        [Required]
        public required WebApiConfiguration MasterCommunication { get; set; }

        [Required]
        public required SqlConnectionConfiguration Database { get; set; }

        [Range(1, short.MaxValue)]
        public short ConnectedAccountLimit { get; set; }

        public byte ServerId { get; set; }

#pragma warning disable CA2227 // Collection properties should be read only
        // The lines of the notice board the client shows on entering the game, at most ten.
        [MaxLength(10)]
        public List<string> NoticeBoard { get; set; } = new();
#pragma warning restore CA2227 // Collection properties should be read only

        public bool SceneOnCreate { get; set; }

        public string? DisplayHost { get; set; }

        public int? DisplayPort { get; set; }

        public bool StartInMaintenance { get; set; }

        // This world is the Act 4 channel: it hosts Glacernon and stays out of the channel list.
        public bool Act4Channel { get; set; }

        // End-to-end tests only: the clock can be moved forward from standard input.
        public bool TestClock { get; set; }

        [Required]
        public string? ServerName { get; set; }

#pragma warning disable CA2227 // Collection properties should be read only
        public FeatureFlags FeatureFlags { get; set; } = new();
#pragma warning restore CA2227 // Collection properties should be read only

        public short MaxItemAmount { get; set; }

        public byte BackpackSize { get; set; }

        public long MaxGoldAmount { get; set; }

        public long MaxBankGoldAmount { get; set; }

        public int MaxSpPoints { get; set; }

        public int MaxAdditionalSpPoints { get; set; }

        // SP 卡取得時的起始等級（0＝關閉，沿用官服 1 級；99＝一拿到就滿級）。只影響 SpLevel，不動 Upgrade／完美度。
        [Range(0, 99)]
        public byte SpCardStartLevel { get; set; }

        // --- MageNos／OpenNos 系全域倍率（預設 1＝官服；Special Zones 預設 100＝不另閘）---
        // 經驗／掉落倍率與地圖 MapInstance.XpRate／DropRate 相乘；Hero／Fairy／Reput／Gold／Partner 獨立乘。
        [Range(1, int.MaxValue)]
        public int RateXp { get; set; } = 1;

        [Range(1, int.MaxValue)]
        public int RateHeroXp { get; set; } = 1;

        [Range(1, int.MaxValue)]
        public int RateSpXp { get; set; } = 1;

        [Range(1, int.MaxValue)]
        public int RateFairyXp { get; set; } = 1;

        [Range(1, long.MaxValue)]
        public long PartnerSpXp { get; set; } = 1;

        [Range(1, int.MaxValue)]
        public int RateReputation { get; set; } = 1;

        [Range(1, int.MaxValue)]
        public int RateDrop { get; set; } = 1;

        [Range(1, int.MaxValue)]
        public int RateGold { get; set; } = 1;

        // 金幣掉落機率百分比（100＝在等級懲罰內必定嘗試掉金）。
        [Range(1, 100)]
        public int RateGoldDrop { get; set; } = 100;

        [Range(1, int.MaxValue)]
        public int QuestDropRate { get; set; } = 1;

        // Land of Death（Cylloan）額外掉落閘：百分比；100＝等同不另閘。
        [Range(1, 100)]
        public byte CylloanPercentRate { get; set; } = 100;

        // Glacernon（Act4）打怪掉落入袋額外閘。
        [Range(1, 100)]
        public byte GlacernonPercentRatePvm { get; set; } = 100;

        // Glacernon PVP 掉落閘（預留；本機尚無 Act4 玩家掉裝路徑）。
        [Range(1, 100)]
        public byte GlacernonPercentRatePvp { get; set; } = 100;

        // --- 強化／完美度調校（蓋過 NosCore.Algorithm 預設；100＝原表；上限唔可超過 Algorithm 表長）---
        // SP 卡強化（翼）上限，官表 20。
        [Range(1, 20)]
        public byte SpUpgradeMax { get; set; } = 20;

        // SP 強化成功率相對原表嘅百分比（100＝原機率；200＝約雙倍，封頂 100% 成功）。
        [Range(1, 1000)]
        public int SpUpgradeSuccessPercent { get; set; } = 100;

        // SP 強化破壞率相對原表（100＝原；0＝唔會毀魂）。
        [Range(0, 1000)]
        public int SpUpgradeDestructionPercent { get; set; } = 100;

        // SP 石完美度上限，官表 100。
        [Range(1, 100)]
        public byte SpPerfectionMax { get; set; } = 100;

        // SP 石成功率相對原表百分比。
        [Range(1, 1000)]
        public int SpPerfectionSuccessPercent { get; set; } = 100;

        // 裝備強化上限，官表 13。
        [Range(1, 13)]
        public byte EquipmentUpgradeMax { get; set; } = 13;

        // 裝備強化成功率相對原表百分比。
        [Range(1, 1000)]
        public int EquipmentUpgradeSuccessPercent { get; set; } = 100;

        // NPC 衝裝（rarify）下限／目標 rare：按一次會連續衝，直至裝備 rare 達到此值先停。
        // 0＝關閉（官服，一擊一輪）；普通裝備最高 rare 7，故對非勇者裝封頂 7。
        // 注意：冇保護卷軸／護符時，失敗會毀裝並中止連衝。
        [Range(0, 8)]
        public byte MinRareOnNpcUpgrade { get; set; }

        // One auto-rarify click stops after this many rounds. 0 or negative falls back to 2000; values above 10000 are clamped.
        public int MaxAutoRarifyRounds { get; set; } = 2000;

        // When true, the overlay may rarify a weapon or armour from the equipment bag without an open NPC window.
        public bool AllowRemoteAutoRarify { get; set; } = true;

        public int ClampedMaxAutoRarifyRounds() => ClampAutoRarifyRounds(MaxAutoRarifyRounds);

        public static int ClampAutoRarifyRounds(int rounds)
        {
            if (rounds <= 0)
            {
                return 2000;
            }

            return rounds > 10000 ? 10000 : rounds;
        }

        // SP 石完美度目標值：嵌一次石會連續嵌，直至完美度達到此值（或材料／金幣不足、到上限）先停。
        // 0＝關閉（官服，一擊一次）；實際目標會封頂於 SpPerfectionMax。
        [Range(0, 100)]
        public byte SpPerfectionTarget { get; set; }

        // 護符用完（Effect 次數耗盡）後自動補上新一件並重新穿上嘅 vnum 清單（官服留空＝唔補）。
        // 例：[4262]＝勇者祝福護符（隨機）用完會自動補一件 4262。
        public List<short> AutoRefillAmuletVNums { get; set; } = new();

        public bool AllClassAvailableOnCreate { get; set; }

        // How long one instance script trigger, or one of its effects, may take before the run is
        // failed and its players sent back.
        public TimeSpan InstanceScriptTimeout { get; set; } = TimeSpan.FromSeconds(30);

#pragma warning disable CA2227 // Collection properties should be read only
        public Dictionary<string, Dictionary<StarterOrigin, List<BasicEquipment>>> BasicEquipments { get; set; } = new();

        public Dictionary<string, Dictionary<StarterOrigin, List<short>>> BasicSkills { get; set; } = new();

        public List<ScheduledEventConfiguration> Events { get; set; } = new();

#pragma warning restore CA2227 // Collection properties should be read only
    }

    public enum StarterOrigin : byte
    {
        CreateAndUpgrade,
        Create56,
        Create80
    }

    public class BasicEquipment
    {
        public short VNum { get; set; }

        public short Amount { get; set; }

        public NoscorePocketType NoscorePocketType { get; set; }

        public sbyte Rare { get; set; }

        public byte Upgrade { get; set; }
    }
}
