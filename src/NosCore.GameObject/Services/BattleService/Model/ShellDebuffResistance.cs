//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using NosCore.Data.Enumerations.Buff;
using NosCore.Data.StaticEntities;

namespace NosCore.GameObject.Services.BattleService.Model;

// 防具殼的抗負面狀態機率（百分比），同時覆蓋一般技能負面卡片與武器殼對應的負面卡片家族。
public readonly record struct ShellDebuffResistance(
    int MinorBleeding = 0,
    int Bleeding = 0,
    int AllBleeding = 0,
    int Blackout = 0,
    int AllBlackouts = 0,
    int HandOfDeath = 0,
    int Freeze = 0,
    int Blind = 0,
    int Bind = 0,
    int WeakenDefence = 0,
    int Shock = 0,
    int Paralysis = 0,
    int AllNegativeEffects = 0)
{
    public bool IsEmpty => this == default;

    // 依全負面、特定負面、同族群負面三層獨立檢定計算最終減免百分比。
    public int ReductionPercent(CardDto card)
    {
        if (IsEmpty || card.BuffType != BuffType.Bad)
        {
            return 0;
        }

        var specific = card.CardId switch
        {
            // 微弱出血同時受「微弱出血」與「出血、微弱出血」抗性保護。
            1 or 189 => MinorBleeding + Bleeding,
            21 or 190 => Bleeding,
            7 or 196 => Blackout,
            59 => HandOfDeath,
            27 or 200 => Freeze,
            37 => Blind,
            99 => Bind,
            68 => WeakenDefence,
            70 => Shock,
            102 => Paralysis,
            _ => card.GroupId == 46 ? HandOfDeath : 0,
        };

        var group = card.GroupId switch
        {
            4 or 124 => AllBlackouts,
            122 => AllBleeding,
            _ => card.CardId is 1 or 21 or 42 ? AllBleeding : 0,
        };

        if (AllNegativeEffects <= 0 && specific <= 0 && group <= 0)
        {
            return 0;
        }

        var passThrough = 1.0;
        if (AllNegativeEffects > 0)
        {
            passThrough *= 1.0 - Math.Clamp(AllNegativeEffects, 0, 100) / 100.0;
        }

        if (specific > 0)
        {
            passThrough *= 1.0 - Math.Clamp(specific, 0, 100) / 100.0;
        }

        if (group > 0)
        {
            passThrough *= 1.0 - Math.Clamp(group, 0, 100) / 100.0;
        }

        return Math.Clamp((int)Math.Round((1.0 - passThrough) * 100.0), 0, 100);
    }
}
