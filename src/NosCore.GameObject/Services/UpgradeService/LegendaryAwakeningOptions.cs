//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Collections.Generic;

namespace NosCore.GameObject.Services.UpgradeService;

// 傳奇覺醒符咒可開出嘅殼屬性池（來源：elementalnos wiki「傳奇覺醒符咒」屬性數值表）。
// Type 為 EquipmentOptionDto.Type（武器 1–43、防具 1–38，即 wiki 防具編號減 50）；
// Level 沿用殼等級編號：普通 C/B/A/S = 1/2/3/4，PvP C/B/A/S = 9/10/11/12。
// 數值為固定範圍，不再乘殼等級。
public static class LegendaryAwakeningOptions
{
    public readonly record struct Entry(byte Type, byte Level, int Minimum, int Maximum);

    public static IReadOnlyList<Entry> Weapon { get; } =
    [
        new(1, 1, 90, 120),  // 攻擊力增加 C Normal
        new(1, 2, 140, 180),  // 攻擊力增加 B Normal
        new(1, 3, 210, 270),  // 攻擊力增加 A Normal
        new(2, 4, 25, 33),  // 攻擊力增加% S Normal
        new(3, 1, 4, 5),  // 攻擊時微弱出血 C Normal
        new(4, 2, 4, 5),  // 攻擊時出血 B Normal
        new(5, 3, 1, 2),  // 攻擊時嚴重出血 A Normal
        new(6, 1, 4, 5),  // 攻擊時暈厥 C Normal
        new(7, 2, 4, 5),  // 攻擊時冰凍 B Normal
        new(8, 3, 4, 5),  // 攻擊時嚴重暈厥 A Normal
        new(9, 1, 8, 10),  // 植物傷害增加 C Normal
        new(9, 2, 12, 20),  // 植物傷害增加 B Normal
        new(10, 4, 60, 75),  // 對所有怪物傷害增加 S Normal
        new(11, 1, 8, 10),  // 魔物傷害增加 C Normal
        new(11, 2, 12, 20),  // 魔物傷害增加 B Normal
        new(12, 2, 8, 10),  // 不死系傷害增加 B Normal
        new(12, 3, 12, 20),  // 不死系傷害增加 A Normal
        new(13, 2, 8, 10),  // 對狼人/凱梅特怪物傷害增加 B Normal
        new(13, 3, 12, 20),  // 對狼人/凱梅特怪物傷害增加 A Normal
        new(15, 1, 5, 9),  // 致命打擊機率增加 C Normal
        new(15, 2, 10, 13),  // 致命打擊機率增加 B Normal
        new(16, 1, 45, 65),  // 致命打擊傷害增加 C Normal
        new(16, 2, 65, 80),  // 致命打擊傷害增加 B Normal
        new(17, 1, 1, 1),  // 施展魔法不受中斷 C Normal
        new(18, 2, 150, 350),  // 火屬性之力增加 B Normal
        new(18, 3, 400, 700),  // 火屬性之力增加 A Normal
        new(19, 2, 150, 350),  // 水屬性之力增加 B Normal
        new(19, 3, 400, 700),  // 水屬性之力增加 A Normal
        new(20, 2, 150, 350),  // 光屬性之力增加 B Normal
        new(20, 3, 400, 700),  // 光屬性之力增加 A Normal
        new(21, 2, 150, 350),  // 暗屬性之力增加 B Normal
        new(21, 3, 400, 700),  // 暗屬性之力增加 A Normal
        new(22, 4, 600, 1000),  // 全體屬性之力增加 S Normal
        new(23, 1, 9, 12),  // MP消耗量減少 C Normal
        new(23, 2, 20, 23),  // MP消耗量減少 B Normal
        new(24, 2, 100, 150),  // 殺死敵方時HP恢復 B Normal
        new(24, 3, 150, 200),  // 殺死敵方時HP恢復 A Normal
        new(25, 2, 100, 150),  // 殺死敵方時MP恢復 B Normal
        new(25, 3, 150, 200),  // 殺死敵方時MP恢復 A Normal
        new(26, 2, 10, 12),  // SL 攻擊力狀態增加 B Normal
        new(26, 3, 15, 18),  // SL 攻擊力狀態增加 A Normal
        new(27, 2, 10, 12),  // SL 防禦力狀態增加 B Normal
        new(27, 3, 15, 18),  // SL 防禦力狀態增加 A Normal
        new(28, 2, 10, 12),  // SL 屬性狀態增加 B Normal
        new(28, 3, 15, 18),  // SL 屬性狀態增加 A Normal
        new(29, 2, 10, 12),  // SL 能量狀態增加 B Normal
        new(29, 3, 15, 18),  // SL 能量狀態增加 A Normal
        new(30, 4, 10, 12),  // SL 所有狀態增加 S Normal
        new(34, 9, 6, 10),  // PVP時攻擊力增加 % C PvP
        new(34, 10, 8, 12),  // PVP時攻擊力增加 % B PvP
        new(34, 11, 17, 23),  // PVP時攻擊力增加 % A PvP
        new(34, 12, 30, 43),  // PVP時攻擊力增加 % S PvP
        new(35, 9, 10, 12),  // PVP時對方防禦力減少% C PvP
        new(35, 10, 10, 15),  // PVP時對方防禦力減少% B PvP
        new(35, 11, 17, 23),  // PVP時對方防禦力減少% A PvP
        new(35, 12, 30, 43),  // PVP時對方防禦力減少% S PvP
        new(36, 10, 4, 8),  // PVP時對方火抵抗力減少 B PvP
        new(36, 11, 8, 15),  // PVP時對方火抵抗力減少 A PvP
        new(37, 10, 4, 8),  // PVP時對方水抵抗力減少 B PvP
        new(37, 11, 8, 15),  // PVP時對方水抵抗力減少 A PvP
        new(38, 10, 4, 8),  // PVP時對方光抵抗力減少 B PvP
        new(38, 11, 8, 15),  // PVP時對方光抵抗力減少 A PvP
        new(39, 10, 4, 8),  // PVP時對方暗抵抗力減少 B PvP
        new(39, 11, 8, 15),  // PVP時對方暗抵抗力減少 A PvP
        new(40, 12, 20, 30),  // PVP時對方全體抵抗力減少 S PvP
        new(42, 9, 50, 60),  // PVP時以15%的機率傷害增加% C PvP
        new(43, 9, 10, 20),  // PVP時對方魔力消滅 C PvP
        new(43, 10, 25, 30),  // PVP時對方魔力消滅 B PvP
        new(43, 11, 40, 50),  // PVP時對方魔力消滅 A PvP
    ];

    public static IReadOnlyList<Entry> Armor { get; } =
    [
        new(1, 1, 40, 70),  // 近距離防禦力增加 C Normal
        new(1, 2, 80, 150),  // 近距離防禦力增加 B Normal
        new(1, 3, 190, 300),  // 近距離防禦力增加 A Normal
        new(2, 1, 40, 70),  // 遠距離防禦力增加 C Normal
        new(2, 2, 80, 150),  // 遠距離防禦力增加 B Normal
        new(2, 3, 190, 300),  // 遠距離防禦力增加 A Normal
        new(3, 1, 40, 70),  // 魔法防禦力增加 C Normal
        new(3, 2, 80, 150),  // 魔法防禦力增加 B Normal
        new(3, 3, 190, 300),  // 魔法防禦力增加 A Normal
        new(4, 4, 28, 35),  // 全體防禦力增加% S Normal
        new(5, 1, 20, 40),  // 微弱出血機率降低 C Normal
        new(6, 2, 20, 40),  // 出血、微弱出血機率降低 B Normal
        new(7, 3, 30, 50),  // 所有出血機率降低 A Normal
        new(8, 1, 20, 40),  // 暈厥機率降低 C Normal
        new(9, 2, 20, 40),  // 所有暈厥機率降低 B Normal
        new(9, 3, 30, 50),  // 所有暈厥機率降低 A Normal
        new(10, 2, 30, 50),  // 亡者之手機率降低 B Normal
        new(10, 3, 40, 60),  // 亡者之手機率降低 A Normal
        new(11, 2, 20, 30),  // 冰凍機率降低 B Normal
        new(11, 3, 40, 60),  // 冰凍機率降低 A Normal
        new(12, 1, 30, 50),  // 黑霧機率降低 C Normal
        new(12, 2, 40, 60),  // 黑霧機率降低 B Normal
        new(13, 2, 40, 60),  // 抽搐機率降低 B Normal
        new(14, 2, 40, 60),  // 弱化防具機率降低 B Normal
        new(15, 1, 30, 60),  // 休克機率降低 C Normal
        new(16, 1, 30, 60),  // 麻痺毒機率降低 C Normal
        new(17, 4, 40, 60),  // 所有負效果機率降低 S Normal
        new(18, 1, 100, 150),  // 休息時 HP恢復率增加 C Normal
        new(18, 2, 180, 300),  // 休息時 HP恢復率增加 B Normal
        new(19, 3, 50, 100),  // 自然 HP恢復率增加 A Normal
        new(20, 1, 100, 150),  // 休息時 MP恢復率增加 C Normal
        new(20, 2, 180, 300),  // 休息時 MP恢復率增加 B Normal
        new(21, 3, 50, 100),  // 自然 MP恢復率增加 A Normal
        new(22, 4, 40, 70),  // 防禦時 HP 再生 S Normal
        new(23, 1, 7, 10),  // 致命打擊遭受機率減少 C Normal
        new(23, 2, 13, 17),  // 致命打擊遭受機率減少 B Normal
        new(24, 2, 8, 10),  // 火屬性抵抗增加 B Normal
        new(24, 3, 10, 20),  // 火屬性抵抗增加 A Normal
        new(25, 2, 8, 10),  // 水屬性抵抗增加 B Normal
        new(25, 3, 10, 20),  // 水屬性抵抗增加 A Normal
        new(26, 2, 8, 10),  // 光屬性抵抗增加 B Normal
        new(26, 3, 10, 20),  // 光屬性抵抗增加 A Normal
        new(27, 2, 8, 10),  // 暗屬性抵抗增加 B Normal
        new(27, 3, 10, 20),  // 暗屬性抵抗增加 A Normal
        new(28, 4, 25, 40),  // 全體屬性抵抗增加 S Normal
        new(33, 9, 10, 12),  // PVP時全體防禦力增加% C PvP
        new(33, 10, 15, 18),  // PVP時全體防禦力增加% B PvP
        new(33, 11, 20, 25),  // PVP時全體防禦力增加% A PvP
        new(33, 12, 35, 48),  // PVP時全體防禦力增加% S PvP
        new(34, 10, 6, 8),  // PVP時近距離攻擊迴避 B PvP
        new(34, 11, 12, 18),  // PVP時近距離攻擊迴避 A PvP
        new(35, 10, 6, 8),  // PVP時遠距離攻擊迴避 B PvP
        new(35, 11, 12, 18),  // PVP時遠距離攻擊迴避 A PvP
        new(36, 10, 6, 8),  // PVP時無視魔法攻擊 B PvP
        new(36, 11, 12, 18),  // PVP時無視魔法攻擊 A PvP
        new(37, 12, 17, 23),  // PVP時所有攻擊迴避 S PvP
        new(38, 11, 1, 1),  // PVP時魔力受到保護 A PvP
    ];
}
