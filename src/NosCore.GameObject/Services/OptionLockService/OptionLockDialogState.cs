//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;

namespace NosCore.GameObject.Services.OptionLockService;

public enum OptionLockDialogStep : byte
{
    ChooseLine,
    ConfirmLock,
    ConfirmUnlock,
}

public sealed class OptionLockDialogState
{
    public Guid GearId { get; init; }

    public byte Line { get; set; }

    public OptionLockDialogStep Step { get; set; }
}
