//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Collections.Generic;
using System.Linq;
using NosCore.Data.Enumerations.Buff;
using NosCore.Data.Enumerations.Items;
using NosCore.Data.StaticEntities;
using NosCore.GameObject.Infastructure;

namespace NosCore.GameObject.Services.BattleService;

/// <summary>
/// Tables built once at startup, on the same model as <see cref="NpcCombatCatalog"/>:
/// NosCore.Data keeps its navigation collections internal, so the rows arrive flat from the
/// DAOs and are grouped here.
/// </summary>
public sealed class CardCatalog : ICardCatalog, ISingletonService
{
    private static readonly IReadOnlyList<BCardDto> EmptyBCards = Array.Empty<BCardDto>();

    private readonly IReadOnlyDictionary<short, CardDto> _cards;
    private readonly IReadOnlyDictionary<short, IReadOnlyList<BCardDto>> _bcardsByCard;
    private readonly IReadOnlyDictionary<short, IReadOnlyList<BCardDto>> _bcardsByItem;
    private readonly HashSet<(short CardId, ItemEffectType Effect)> _grants;
    private readonly IReadOnlyDictionary<CardTrigger, CardDto> _triggered;
    private readonly IReadOnlyDictionary<int, short> _wingCardByDesign;

    public CardCatalog(List<CardDto> cards, List<BCardDto> bCards, List<ItemDto> items)
    {
        // Duplicate cards should not exist, but a database imported twice does happen: keep
        // the first and carry on rather than bringing the startup down.
        _cards = cards
            .GroupBy(c => c.CardId)
            .ToDictionary(g => g.Key, g => g.First());

        _bcardsByCard = bCards
            .Where(b => b.CardId.HasValue)
            .GroupBy(b => b.CardId.GetValueOrDefault())
            .ToDictionary(g => g.Key, g => (IReadOnlyList<BCardDto>)g.ToArray());

        _bcardsByItem = bCards
            .Where(b => b.ItemVNum.HasValue)
            .GroupBy(b => b.ItemVNum.GetValueOrDefault())
            .ToDictionary(g => g.Key, g => (IReadOnlyList<BCardDto>)g.ToArray());

        _grants = items
            .Where(i => i.Effect != ItemEffectType.NoEffect)
            .Select(i => (Card: GrantedCardId(i.VNum), i.Effect))
            .Where(g => g.Card.HasValue)
            .Select(g => (g.Card.GetValueOrDefault(), g.Effect))
            .ToHashSet();

        _triggered = _cards.Values
            .Where(c => c.Trigger != CardTrigger.None)
            .GroupBy(c => c.Trigger)
            .ToDictionary(g => g.Key, g => g.First());

        var wingCards = items
            .Where(i => i.Effect == ItemEffectType.ChangeSpecialistWings)
            .Select(i => (Design: i.EffectValue, Card: GrantedCardId(i.VNum)))
            .Where(w => w.Card.HasValue)
            .GroupBy(w => w.Design)
            .ToDictionary(g => g.Key, g => g.First().Card.GetValueOrDefault());
        // 道具表的 BUFF 列大多是空的，資料庫只剩少數翅膀有卡。
        // 這裡用卡片名稱對得上的造型補上，換翼時才拿得到附加能力。
        foreach (var design in Enumerable.Range(1, 121))
        {
            if (wingCards.ContainsKey(design) || OfficialWingCard(design) is not { } cardId || !_cards.ContainsKey(cardId))
            {
                continue;
            }

            wingCards[design] = cardId;
            _grants.Add((cardId, ItemEffectType.ChangeSpecialistWings));
        }

        _wingCardByDesign = wingCards;
    }

    // 卡片名稱和翅膀道具名稱一致的才列入。1 到 4（天使、惡魔、火、冰）官方沒有附加能力。
    private static short? OfficialWingCard(int design) => design switch
    {
        5 => 4002,
        6 => 387,
        7 => 395,
        8 => 396,
        9 => 397,
        10 => 398,
        11 => 410,
        12 => 411,
        13 => 444,
        14 => 663,
        15 => 686,
        16 => 755,
        17 => 838,
        18 => 851,
        19 => 926,
        20 => 985,
        >= 21 and <= 27 => 1444,
        28 => 4062,
        29 => 4121,
        >= 30 and <= 36 => 4183,
        37 => 4234,
        _ => null,
    };

    public CardDto? GetCard(short cardId) => _cards.GetValueOrDefault(cardId);

    public IReadOnlyList<BCardDto> GetCardBCards(short cardId) =>
        _bcardsByCard.TryGetValue(cardId, out var list) ? list : EmptyBCards;

    public IReadOnlyList<BCardDto> GetItemBCards(short itemVnum) =>
        _bcardsByItem.TryGetValue(itemVnum, out var list) ? list : EmptyBCards;

    public CardDto? GetItemCard(short itemVnum) =>
        GrantedCardId(itemVnum) is { } cardId ? GetCard(cardId) : null;

    public bool IsGrantedBy(short cardId, ItemEffectType effect) => _grants.Contains((cardId, effect));

    public CardDto? GetSpecialistWingsCard(short design) =>
        _wingCardByDesign.TryGetValue(design, out var cardId) ? GetCard(cardId) : null;

    public CardDto? GetTriggeredCard(CardTrigger trigger) => _triggered.GetValueOrDefault(trigger);

    private short? GrantedCardId(short itemVnum) =>
        (short?)GetItemBCards(itemVnum).FirstOrDefault(b => b.Type == BCardType.CardType.Buff)?.SecondData;
}
