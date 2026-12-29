using Based.Runtime;
using Based.UI;

namespace Based.Content.Guests;

// The journal pages of other mods' builds. S1API rebuilds a saved quest by its class name, and those builds are not known
// when Based is compiled, so running builds share this pool: the engine gives each one a page when it is ordered and the
// save keeps the number. A page whose mod is missing stands in the journal as paused until the mod is back.
public abstract class GuestQuest : ConstructionQuest
{
    protected abstract int Slot { get; }

    private Core.UpgradeState? Owner => Mod.Engine.PageOwner(Slot);

    protected override string BaseId => Owner?.BaseId ?? "";
    protected override string? UpgradeId => Owner?.UpgradeId;
}

internal static class GuestQuests
{
    private static readonly Type[] Pool =
    {
        typeof(GuestQuest01), typeof(GuestQuest02), typeof(GuestQuest03), typeof(GuestQuest04),
        typeof(GuestQuest05), typeof(GuestQuest06), typeof(GuestQuest07), typeof(GuestQuest08),
        typeof(GuestQuest09), typeof(GuestQuest10), typeof(GuestQuest11), typeof(GuestQuest12),
        typeof(GuestQuest13), typeof(GuestQuest14), typeof(GuestQuest15), typeof(GuestQuest16)
    };

    // The class of a page number, or null for a build that got none.
    internal static Type? Of(int page) => page >= 1 && page <= Pool.Length ? Pool[page - 1] : null;

    internal static void Validate()
    {
        if (Pool.Length != Core.UpgradeEngine.PagePool) throw new InvalidOperationException("The pool of journal pages has " + Pool.Length + " classes for " + Core.UpgradeEngine.PagePool + " numbers.");
    }
}

public sealed class GuestQuest01 : GuestQuest { protected override int Slot => 1; }
public sealed class GuestQuest02 : GuestQuest { protected override int Slot => 2; }
public sealed class GuestQuest03 : GuestQuest { protected override int Slot => 3; }
public sealed class GuestQuest04 : GuestQuest { protected override int Slot => 4; }
public sealed class GuestQuest05 : GuestQuest { protected override int Slot => 5; }
public sealed class GuestQuest06 : GuestQuest { protected override int Slot => 6; }
public sealed class GuestQuest07 : GuestQuest { protected override int Slot => 7; }
public sealed class GuestQuest08 : GuestQuest { protected override int Slot => 8; }
public sealed class GuestQuest09 : GuestQuest { protected override int Slot => 9; }
public sealed class GuestQuest10 : GuestQuest { protected override int Slot => 10; }
public sealed class GuestQuest11 : GuestQuest { protected override int Slot => 11; }
public sealed class GuestQuest12 : GuestQuest { protected override int Slot => 12; }
public sealed class GuestQuest13 : GuestQuest { protected override int Slot => 13; }
public sealed class GuestQuest14 : GuestQuest { protected override int Slot => 14; }
public sealed class GuestQuest15 : GuestQuest { protected override int Slot => 15; }
public sealed class GuestQuest16 : GuestQuest { protected override int Slot => 16; }
