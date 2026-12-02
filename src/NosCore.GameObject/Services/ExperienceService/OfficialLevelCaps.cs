//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Algorithm.HeroExperienceService;
using NosCore.Algorithm.JobExperienceService;
using NosCore.Shared.Enumerations;
using System;

namespace NosCore.GameObject.Services.ExperienceService;

// 港版：職業等級沿用官方 80（冒險家 20）。覺醒等級上限是 99。
// 套件裡的表只算到職業 80、英雄 60。超出就直接查表會把進圖打成斷線。
public static class OfficialLevelCaps
{
    public const byte MaxAwLevel = 99;
    public const byte MaxJobLevel = 80;
    public const byte MaxAdventurerJobLevel = 20;
    private const byte PackagedHeroLevel = 60;

    public static byte JobCap(CharacterClassType @class) =>
        @class == CharacterClassType.Adventurer ? MaxAdventurerJobLevel : MaxJobLevel;

    public static byte ClampJobLevel(CharacterClassType @class, byte level)
    {
        var cap = JobCap(@class);
        return level > cap ? cap : level;
    }

    public static byte ClampAwLevel(byte level) => level > MaxAwLevel ? MaxAwLevel : level;

    public static long JobExperience(IJobExperienceService service, CharacterClassType @class, byte level)
    {
        if (level < 1 || level > JobCap(@class))
        {
            return 0;
        }

        return service.GetJobExperience(@class, level);
    }

    // 55 級之後官方每一級是上一級的 1.15 倍。61 到 99 沿用同一條曲線。
    public static long AwakeningExperience(IHeroExperienceService service, byte level)
    {
        if (level is < 1 or > MaxAwLevel)
        {
            return 0;
        }

        if (level <= PackagedHeroLevel)
        {
            return service.GetHeroExperience(level);
        }

        var experience = service.GetHeroExperience(PackagedHeroLevel);
        for (var current = PackagedHeroLevel; current < level; current++)
        {
            experience = (long)Math.Floor(experience * 1.15);
        }

        return experience;
    }
}
