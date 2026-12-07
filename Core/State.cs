namespace Based.Core;

public interface IAuthority
{
    bool CanMutate { get; }
}

public enum UpgradeStage { RightsMissing, RightsOwned, Constructing, Complete }
public enum PurchaseKind { Rights, Construction }
public enum PurchaseStatus { PaymentPending, Applied, Rejected, RefundRequired }

public sealed record PurchaseCommand(string CommandId, string BaseId, string UpgradeId,
    PurchaseKind Kind, string PayerId);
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
    public List<UpgradeState> Upgrades { get; set; } = new();
    public List<PurchaseRecord> Purchases { get; set; } = new();
    // The ids of the latest tips, so a tip a client sends again after a lost answer counts once.
    public List<string> TipIds { get; set; } = new();
}

public sealed class UpgradeState
{
    public string BaseId { get; set; } = "";
    public string UpgradeId { get; set; } = "";
    public UpgradeStage Stage { get; set; }
    public int CompletedCycles { get; set; }
    public int RightsPaid { get; set; }
    public int ConstructionPaid { get; set; }
    public long LastSleepCycle { get; set; } = -1;
    // Dollars the crew got as tips during this build, cash and product value together.
    public int Tips { get; set; }
    // Rain has already cost this build its one night. Cleared when the build is ordered again or completes.
    public bool RainDelayed { get; set; }
    // The sleep cycle that rain took; only meaningful while RainDelayed is set.
    public long RainDelayedCycle { get; set; }
    // True from the rained-out night until the next night is processed.
    public bool WasRainedOut() => RainDelayed && LastSleepCycle == RainDelayedCycle;
    // A hidden upgrade the player found in the world; only then can it be bought and shown.
    public bool Discovered { get; set; }
    // The last sleep cycle whose missed discovery chance was already reported to the player, so each night reports once.
    public long NoticeCycle { get; set; } = -1;
    // Progress of the story that comes with this upgrade, such as a quest that starts once it is built. Only moves forward.
    public int StoryStep { get; set; }
    // Players who already had the one-time event of this upgrade, such as a scare on first entry.
    public List<string> SeenBy { get; set; } = new();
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
    public PurchaseRecord Copy() => new() { Command = Command, Result = Result };
}
