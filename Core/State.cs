namespace Based.Core;

public interface IAuthority
{
    bool CanMutate { get; }
}

public enum UpgradeStage { RightsMissing, RightsOwned, Constructing, Complete }
public enum PurchaseKind { Rights, Construction }
public enum PurchaseStatus { PaymentPending, Applied, Rejected, RefundRequired }

// Movers: the construction order includes the crew moving what stands on the marked walls (CrewMove.Fee on top).
public sealed record PurchaseCommand(string CommandId, string BaseId, string UpgradeId,
    PurchaseKind Kind, string PayerId, bool Movers = false);

public static class CrewMove
{
    // The price of the crew clearing the marked walls before a build and putting everything back after it.
    public const int Fee = 2000;
}
public sealed record PaymentRequest(string CommandId, string PayerId, int Amount);
public sealed record PaymentAcknowledgement(bool Succeeded, string ReceiptId, string PayerId, int Amount);
public sealed record PurchaseResult(PurchaseStatus Status, string Reason, long Revision,
    PaymentRequest? Payment = null, string? ReceiptId = null);
public sealed record TransitionResult(bool Applied, string Reason, long Revision);
public sealed record UndoResult(bool Applied, string Reason, long Revision, int Refund = 0, string PayerId = "");

// These mutable DTOs carry only managed data for the Saveable serializer.
public sealed class BasedState
{
    public int SchemaVersion { get; set; } = 1;
    public long Revision { get; set; }
    public long LastSleepCycle { get; set; } = -1;
    // The host's SkipBuildNights setting, filled in the snapshot a client receives.
    public bool SkipBuildNights { get; set; }
    public List<UpgradeState> Upgrades { get; set; } = new();
    // Bought or begun builds whose definition is missing now, because the mod that brings it is not loaded or dropped the
    // build. They wait here untouched and go back to Upgrades once the definition returns. Host only.
    public List<UpgradeState> Parked { get; set; } = new();
    public List<PurchaseRecord> Purchases { get; set; } = new();
    // The ids of the latest tips, so a tip a client sends again after a lost answer counts once.
    public List<string> TipIds { get; set; } = new();
    // What the crew took off the marked walls for a build, until it is back in the room.
    public List<MoveJob> Moves { get; set; } = new();
    // Named story values that belong to no single build, such as how far a quest line has come. Older saves have none.
    public List<StoryFact> Facts { get; set; } = new();
    // Papers the players hung on a wall. Older saves have none.
    public List<HungPaper> Papers { get; set; } = new();
}

// One paper on a wall, in world coordinates. Yaw is the direction the wall faces, Roll the tilt of the sheet. Lying is
// set once the wall behind it is gone and the paper is on the floor. Arg is the number the item carries (a day).
public sealed class HungPaper
{
    public string Id { get; set; } = "";
    public string Item { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }
    public float Roll { get; set; }
    public bool Lying { get; set; }
    public int Arg { get; set; }

    public HungPaper Copy() => (HungPaper)MemberwiseClone();
}

// One named story value: a number the host sets and the players who have had it.
public sealed class StoryFact
{
    public string Key { get; set; } = "";
    public int Value { get; set; }
    public List<string> Players { get; set; } = new();

    public StoryFact Copy() => new() { Key = Key, Value = Value, Players = (Players ?? new List<string>()).ToList() };
}

// The crew's move for one build. Items hold each moved object's own game save data, Refs the links other objects had to
// them (a botanist's pots, a route's station), and Grids and Surfaces the placement areas nobody may build on until the
// items are back. Packed is set once the walls were cleared, also when nothing stood there.
public sealed class MoveJob
{
    public string BaseId { get; set; } = "";
    public string UpgradeId { get; set; } = "";
    public bool Packed { get; set; }
    // Set by a crew that takes each object out of Items as soon as it stands again. A record without it comes from a
    // Based up to 1.11.4, which listed every object until the last link was restored.
    public bool DropsReturned { get; set; }
    public List<MovedItem> Items { get; set; } = new();
    public List<MovedRef> Refs { get; set; } = new();
    public List<string> Grids { get; set; } = new();
    public List<string> Surfaces { get; set; } = new();

    public MoveJob Copy() => new()
    {
        BaseId = BaseId, UpgradeId = UpgradeId, Packed = Packed, DropsReturned = DropsReturned,
        Items = (Items ?? new()).Select(i => i with { }).ToList(),
        Refs = (Refs ?? new()).Select(r => r with { }).ToList(),
        Grids = (Grids ?? new()).ToList(), Surfaces = (Surfaces ?? new()).ToList()
    };
}

// Json is the game's DynamicSaveData of the object, as the game writes it into a property's save. X, Y, Z is where it
// stood, the start of the search for a free spot when its own spot is gone.
public sealed record MovedItem(string Guid, string Name, string Json, float X = 0, float Y = 0, float Z = 0);

// One configuration field of an object that stays (Owner: a placed object's or an employee's GUID), saved before the moved
// objects left. Kind names the field type, Json its game data.
public sealed record MovedRef(string Owner, int Field, string Kind, string Json);

public sealed class UpgradeState
{
    public string BaseId { get; set; } = "";
    public string UpgradeId { get; set; } = "";
    public UpgradeStage Stage { get; set; }
    public int CompletedCycles { get; set; }
    public int RightsPaid { get; set; }
    public int ConstructionPaid { get; set; }
    // The construction order included the crew moving what stood on the marked walls.
    public bool Movers { get; set; }
    public long LastSleepCycle { get; set; } = -1;
    // Dollars the crew got as tips during this build, cash and product value together.
    public int Tips { get; set; }
    // Rain has already cost this build its one night. Cleared when the build is ordered again or completes.
    public bool RainDelayed { get; set; }
    // The sleep cycle that rain took; only meaningful while RainDelayed is set.
    public long RainDelayedCycle { get; set; }
    // The state revision that applied the construction order, so builds under construction sort by who was first. 0 in
    // saves from before it was kept.
    public long OrderedAt { get; set; }
    // The shared journal page of a build whose definition has PooledPage, from 1; 0 without one.
    public int Page { get; set; }
    // True from the rained-out night until the next night is processed.
    public bool WasRainedOut() => RainDelayed && LastSleepCycle == RainDelayedCycle;
    // A hidden upgrade the player found in the world; only then can it be bought and shown.
    public bool Discovered { get; set; }
    // The last sleep cycle whose missed discovery chance was already reported to the player, so each night reports once.
    public long NoticeCycle { get; set; } = -1;
    // Progress of the story that comes with this upgrade, such as a quest that starts once it is built. Only moves forward.
    public int StoryStep { get; set; }
    // How many things the players handed over for this upgrade's story, counted up for good.
    public int Offerings { get; set; }
    // Players who already had the one-time event of this upgrade, such as a scare on first entry.
    public List<string> SeenBy { get; set; } = new();
    // Whether losing this record would cost the player something.
    public bool HasProgress() => Stage != UpgradeStage.RightsMissing || RightsPaid > 0 || ConstructionPaid > 0 || CompletedCycles > 0 ||
        Discovered || StoryStep > 0 || Offerings > 0;
    public UpgradeState Copy()
    {
        var copy = (UpgradeState)MemberwiseClone();
        copy.SeenBy = (SeenBy ?? new List<string>()).ToList();
        return copy;
    }
}

public sealed class PurchaseRecord
{
    public PurchaseCommand Command { get; set; } = null!;
    public PurchaseResult Result { get; set; } = null!;
    // The builds one construction order finishes while build nights are skipped; empty for a normal order.
    public List<string> Covers { get; set; } = new();
    public PurchaseRecord Copy() => new() { Command = Command, Result = Result, Covers = (Covers ?? new()).ToList() };
}
