using System.Collections.Generic;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Services.ItemGenerationService.Item;

namespace NosCore.GameObject.Services.OptionLockService;

// Names follow the HK client conststring shell lines 2827-2874 (weapon) and 2875-2916 (armor).
public static class ShellOptionNames
{
    public static string Label(WearableInstance gear, byte type)
    {
        var names = gear.Item.ItemType == ItemType.Armor ? Armor : Weapon;
        return names.TryGetValue(type, out var name) ? name : $"類型 {type}";
    }

    public static string Label(WearableInstance gear, EquipmentOptionDto option) =>
        Label(gear, option.Type);

    public static IReadOnlyDictionary<byte, string> For(WearableInstance gear) =>
        gear.Item.ItemType == ItemType.Armor ? Armor : Weapon;

    public static IReadOnlyDictionary<byte, string> ForWeapon() => Weapon;

    private static readonly Dictionary<byte, string> Weapon = new()
    {
        [1] = "攻擊力增加",
        [2] = "攻擊力增加%",
        [3] = "攻擊時微弱出血",
        [4] = "攻擊時出血",
        [5] = "攻擊時嚴重出血",
        [6] = "攻擊時暈厥",
        [7] = "攻擊時冰凍",
        [8] = "攻擊時嚴重暈厥",
        [9] = "植物傷害增加",
        [10] = "動物傷害增加",
        [11] = "魔物傷害增加",
        [12] = "不死系傷害增加",
        [13] = "對狼人/凱梅特怪物傷害增加",
        [14] = "大型怪物傷害增加",
        [15] = "致命打擊機率增加",
        [16] = "致命打擊傷害增加",
        [17] = "施展魔法不受中斷",
        [18] = "火屬性之力增加",
        [19] = "水屬性之力增加",
        [20] = "光屬性之力增加",
        [21] = "暗屬性之力增加",
        [22] = "全體屬性之力增加",
        [23] = "MP消耗量減少",
        [24] = "殺死敵方時HP恢復",
        [25] = "殺死敵方時MP恢復",
        [26] = "SL 攻擊力狀態增加",
        [27] = "SL 防禦力狀態增加",
        [28] = "SL 屬性狀態增加",
        [29] = "SL 能量狀態增加",
        [30] = "SL 所有狀態增加",
        [31] = "黃金獲得量增加",
        [32] = "EXP 獲得量增加",
        [33] = "CXP 獲得量增加",
        [34] = "PVP時攻擊力增加",
        [35] = "PVP時對方防禦力減少",
        [36] = "PVP時對方火抵抗力減少",
        [37] = "PVP時對方水抵抗力減少",
        [38] = "PVP時對方光抵抗力減少",
        [39] = "PVP時對方暗抵抗力減少",
        [40] = "PVP時對方全體抵抗力減少",
        [41] = "PVP時一律命中",
        [42] = "PVP時以15%的機率傷害增加",
        [43] = "PVP時對方魔力消滅",
        [44] = "PVP時有25%機率會造成火屬性抵抗能力無作用",
        [45] = "PVP時有25%機率會造成水屬性抵抗能力無作用",
        [46] = "PVP時有25%機率會造成光屬性抵抗能力無作用",
        [47] = "PVP時有25%機率會造成暗屬性抵抗能力無作用",
        [48] = "殺死敵方時sp恢復",
    };

    private static readonly Dictionary<byte, string> Armor = new()
    {
        [1] = "近距離防禦力增加",
        [2] = "遠距離防禦力增加",
        [3] = "魔法防禦力增加",
        [4] = "全體防禦力增加%",
        [5] = "微弱出血機率降低",
        [6] = "出血、微弱出血機率降低",
        [7] = "所有出血機率降低",
        [8] = "暈厥機率降低",
        [9] = "所有暈厥機率降低",
        [10] = "亡者之手機率降低",
        [11] = "冰凍機率降低",
        [12] = "黑霧機率降低",
        [13] = "抽搐機率降低",
        [14] = "弱化防具機率降低",
        [15] = "休克機率降低",
        [16] = "麻痺毒機率降低",
        [17] = "所有負效果機率降低",
        [18] = "休息時 HP恢復率增加",
        [19] = "自然 HP恢復率增加",
        [20] = "休息時 MP恢復率增加",
        [21] = "自然 MP恢復率增加",
        [22] = "防禦時 HP 再生",
        [23] = "致命打擊遭受機率減少",
        [24] = "火屬性抵抗增加",
        [25] = "水屬性抵抗增加",
        [26] = "光屬性抵抗增加",
        [27] = "暗屬性抵抗增加",
        [28] = "全體屬性抵抗增加",
        [29] = "面子減低量減少",
        [30] = "生產點數消耗量減少",
        [31] = "小遊戲生產機率增加",
        [32] = "裝備恢復量增加",
        [33] = "PVP時全體防禦力增加",
        [34] = "PVP時近距離攻擊迴避",
        [35] = "PVP時遠距離攻擊迴避",
        [36] = "PVP時無視魔法攻擊",
        [37] = "PVP時所有攻擊迴避",
        [38] = "PVP時魔力受到保護",
        [39] = "PVP時不會受到火傷害",
        [40] = "PVP時不會受到水傷害",
        [41] = "PVP時不會受到光傷害",
        [42] = "PVP時不會受到暗傷害",
    };
}
