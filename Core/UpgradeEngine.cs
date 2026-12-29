namespace Based.Core;

public sealed class UpgradeEngine
{
    private readonly object _gate = new();
    private readonly IAuthority _authority;
    private readonly Dictionary<string, BaseDefinition> _definitions;
    private BasedState _state = new();
    private long _purchaseVersion;

    // Core has no logger, so the runtime subscribes here to report what a restore had to adapt.
    public event Action<string>? MigrationWarning;

    // The host's setting: a construction order pays for every build the site still lacks and finishes them at once.
    public Func<bool> SkipSetting { get; set; } = () => false;

    // The host's setting on every peer; a client reads it from the host's snapshot.
    public bool SkipsNights { get { lock (_gate) return _authority.CanMutate ? SkipSetting() : _state.SkipBuildNights; } }

    // The builds such an order finished, raised on the host.
    public event Action<string, IReadOnlyList<string>>? FinishedAtOnce;

    public UpgradeEngine(IEnumerable<BaseDefinition> definitions, IAuthority authority)
    {
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _definitions = DefinitionRegistry.Create(definitions);
        Reset();
    }

    public IReadOnlyList<BaseDefinition> Definitions => Array.AsReadOnly(_definitions.Values.ToArray());

    // Adds the bases other mods bring, before the first save is loaded. The state starts over with them.
    public void AddDefinitions(IEnumerable<BaseDefinition> definitions)
    {
        var added = DefinitionRegistry.Create(definitions);
        lock (_gate)
        {
            var twice = added.Keys.FirstOrDefault(_definitions.ContainsKey);
            if (twice != null) throw new DefinitionException("Duplicate base: " + twice);
            foreach (var pair in added) _definitions.Add(pair.Key, pair.Value);
            Reset();
        }
    }

    // How many shared journal pages there are for builds with PooledPage.
    public const int PagePool = 16;

    // The build a shared journal page belongs to: the one under construction, else the last one ordered that had it.
    // Null for a page nobody has or whose build is parked.
    public UpgradeState? PageOwner(int page)
    {
        lock (_gate)
            return page < 1 ? null : _state.Upgrades.Where(u => u.Page == page)
                .OrderByDescending(u => u.Stage == UpgradeStage.Constructing).ThenByDescending(u => u.OrderedAt).FirstOrDefault()?.Copy();
    }

    // A page no build ever had, else one whose builds are all finished; 0 when every page is taken.
    private int FreePage()
    {
        var pages = Enumerable.Range(1, PagePool).ToArray();
        var all = _state.Upgrades.Concat(_state.Parked).Where(u => u.Page > 0).ToArray();
        int unused = pages.FirstOrDefault(p => all.All(u => u.Page != p));
        return unused != 0 ? unused : pages.FirstOrDefault(p => all.All(u => u.Page != p || u.Stage == UpgradeStage.Complete));
    }

    public long Revision { get { lock (_gate) return _state.Revision; } }

    // Counts every change to the purchase records. Reservations do not move the revision, so a caller
    // compares both to tell a real state change from a retransmitted packet.
    public long PurchaseVersion { get { lock (_gate) return _purchaseVersion; } }

    public UpgradeState GetUpgrade(string baseId, string upgradeId)
    {
        lock (_gate) return FindState(baseId, upgradeId).Copy();
    }

    public string? CurrentPhase(string baseId, string upgradeId)
    {
        lock (_gate)
        {
            var state = FindState(baseId, upgradeId);
            if (state.Stage != UpgradeStage.Constructing) return null;
            return FindDefinition(baseId, upgradeId).Phases.LastOrDefault(p => p.AfterSleepCycles <= state.CompletedCycles)?.Id;
        }
    }

    public IReadOnlyList<AppliedEffect> CompletedEffects(string baseId)
    {
        lock (_gate)
        {
            if (!_definitions.ContainsKey(baseId)) throw new KeyNotFoundException("Unknown base: " + baseId);
            return _state.Upgrades.Where(s => s.BaseId == baseId && s.Stage == UpgradeStage.Complete)
                .SelectMany(s => FindDefinition(s.BaseId, s.UpgradeId).Effects.Select(e => new AppliedEffect(s.BaseId, s.UpgradeId, e))).ToArray();
        }
    }

    public PurchaseResult BeginPurchase(PurchaseCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        lock (_gate)
        {
            if (!_authority.CanMutate) return Reject("host-required");
            if (string.IsNullOrWhiteSpace(command.CommandId) || string.IsNullOrWhiteSpace(command.PayerId)) return Reject("invalid-command");
            var existing = _state.Purchases.Find(p => p.Command.CommandId == command.CommandId);
            if (existing != null) return existing.Command == command ? existing.Result : Reject("command-id-conflict");
            // A new request from the same payer means the earlier one was abandoned on their side.
            // If that one was debited after all, its late acknowledgement ends in a refund.
            if (_state.Purchases.RemoveAll(p => p.Result.Status == PurchaseStatus.PaymentPending && p.Command.PayerId == command.PayerId &&
                    p.Command.BaseId == command.BaseId && p.Command.UpgradeId == command.UpgradeId) > 0) _purchaseVersion++;
            string? reason = CanPurchase(command, checkReservation: true);
            // A rejection reserves nothing and is evaluated again on retry, so it is not stored.
            if (reason != null) return Reject(reason);
            var definition = FindDefinition(command.BaseId, command.UpgradeId);
            var covers = command.Kind == PurchaseKind.Construction && SkipsNights ? Bundle(command.BaseId, command.UpgradeId) : new List<string>();
            int amount = command.Kind == PurchaseKind.Rights ? definition.RightsPrice
                : covers.Count > 0 ? PriceOf(command.BaseId, covers)
                : definition.ConstructionPrice + (command.Movers ? CrewMove.Fee : 0);
            var result = new PurchaseResult(PurchaseStatus.PaymentPending, "payment-required", _state.Revision,
                new PaymentRequest(command.CommandId, command.PayerId, amount));
            _state.Purchases.Add(new PurchaseRecord { Command = command, Result = result, Covers = covers });
            _purchaseVersion++;
            return result;
        }
    }

    public PurchaseResult AcknowledgePayment(string commandId, PaymentAcknowledgement acknowledgement)
    {
        ArgumentNullException.ThrowIfNull(acknowledgement);
        lock (_gate)
        {
            if (!_authority.CanMutate) return Reject("host-required");
            var record = _state.Purchases.Find(p => p.Command.CommandId == commandId);
            if (record == null) return AcknowledgeWithoutRecord(commandId, acknowledgement);
            if (record.Result.Status != PurchaseStatus.PaymentPending) return record.Result;
            var request = record.Result.Payment!;
            if (!acknowledgement.Succeeded)
            {
                var declined = Reject(record.Result.Reason == "cancellation-requested" ? "cancelled-before-payment" : "payment-declined");
                _state.Purchases.Remove(record);
                _purchaseVersion++;
                return declined;
            }
            if (string.IsNullOrWhiteSpace(acknowledgement.ReceiptId)) return Reject("receipt-required");
            if (acknowledgement.Amount < 0 || string.IsNullOrWhiteSpace(acknowledgement.PayerId)) return Reject("invalid-payment-acknowledgement");
            // A receipt is consumed once across commands; transport must authenticate its payer.
            if (_state.Purchases.Any(p => p != record && p.Result.ReceiptId == acknowledgement.ReceiptId)) return Reject("receipt-already-used");
            string? reason = record.Result.Reason == "cancellation-requested" ? "cancelled-after-payment" :
                acknowledgement.PayerId != request.PayerId ? "payer-mismatch" :
                acknowledgement.Amount != request.Amount ? "amount-mismatch" : CanPurchase(record.Command, checkReservation: false);
            if (reason != null)
            {
                record.Result = new(PurchaseStatus.RefundRequired, reason, _state.Revision,
                    new PaymentRequest(commandId, acknowledgement.PayerId, acknowledgement.Amount), acknowledgement.ReceiptId);
                _purchaseVersion++;
                return record.Result;
            }
            var state = FindState(record.Command.BaseId, record.Command.UpgradeId);
            if (record.Command.Kind == PurchaseKind.Rights)
            {
                state.RightsPaid = request.Amount;
                state.Stage = FindDefinition(record.Command.BaseId, record.Command.UpgradeId).IsPermit ? UpgradeStage.Complete : UpgradeStage.RightsOwned;
            }
            else if (record.Covers.Count > 0)
            {
                foreach (string id in record.Covers)
                {
                    var covered = FindState(record.Command.BaseId, id);
                    var build = FindDefinition(record.Command.BaseId, id);
                    if (covered.Stage == UpgradeStage.RightsMissing) covered.RightsPaid = build.RightsPrice;
                    covered.ConstructionPaid = build.ConstructionPrice;
                    covered.CompletedCycles = build.ConstructionCycles;
                    covered.Stage = UpgradeStage.Complete;
                    covered.LastSleepCycle = _state.LastSleepCycle;
                    covered.RainDelayed = false;
                    covered.RainDelayedCycle = 0;
                }
                FinishedAtOnce?.Invoke(record.Command.BaseId, record.Covers.ToArray());
            }
            else
            {
                state.ConstructionPaid = request.Amount;
                state.Movers = record.Command.Movers;
                state.Stage = UpgradeStage.Constructing;
                state.OrderedAt = _state.Revision + 1;
                state.Page = FindDefinition(record.Command.BaseId, record.Command.UpgradeId).PooledPage ? FreePage() : 0;
                state.LastSleepCycle = _state.LastSleepCycle;
                state.RainDelayed = false;
                state.RainDelayedCycle = 0;
            }
            _state.Revision++;
            _purchaseVersion++;
            record.Result = new(PurchaseStatus.Applied, "applied", _state.Revision, request, acknowledgement.ReceiptId);
            return record.Result;
        }
    }

    public PurchaseResult CancelPurchase(string commandId)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return Reject("host-required");
            var record = _state.Purchases.Find(p => p.Command.CommandId == commandId);
            if (record == null) return Reject("unknown-command");
            if (record.Result.Status != PurchaseStatus.PaymentPending) return record.Result;
            // Keep the reservation until the debit adapter confirms no charge or a refund.
            record.Result = record.Result with { Reason = "cancellation-requested" };
            _purchaseVersion++;
            return record.Result;
        }
    }

    // Frees the reservation of a payer who will not finish, without waiting for an acknowledgement.
    // The record goes away, so a debit that still arrives later is answered by AcknowledgeWithoutRecord.
    public PurchaseResult ReleasePurchase(string commandId)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return Reject("host-required");
            var record = _state.Purchases.Find(p => p.Command.CommandId == commandId);
            if (record == null) return Reject("unknown-command");
            if (record.Result.Status != PurchaseStatus.PaymentPending) return record.Result;
            _state.Purchases.Remove(record);
            _purchaseVersion++;
            return Reject("payment-released");
        }
    }

    public PurchaseRecord? FindPurchase(string commandId)
    {
        lock (_gate) return _state.Purchases.Find(p => p.Command.CommandId == commandId)?.Copy();
    }

    public IReadOnlyList<PurchaseRecord> PendingPurchases()
    {
        lock (_gate) return _state.Purchases.Where(p => p.Result.Status == PurchaseStatus.PaymentPending).Select(p => p.Copy()).ToArray();
    }

    public PurchaseResult AcknowledgeRefund(string commandId, string receiptId)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return Reject("host-required");
            var record = _state.Purchases.Find(p => p.Command.CommandId == commandId);
            // Refunds settle without a stored record: a released command never had one left, and a
            // retransmit after the first acknowledgement finds the record already gone.
            if (record == null) return Reject("refunded");
            if (record.Result.Status != PurchaseStatus.RefundRequired) return record.Result;
            if (record.Result.ReceiptId != receiptId) return Reject("receipt-mismatch");
            _state.Purchases.Remove(record);
            _purchaseVersion++;
            return record.Result with { Status = PurchaseStatus.Rejected, Reason = "refunded" };
        }
    }

    // A base in heldBases keeps its build where it is for this night (something stands in the way on that site);
    // the builds of every other base move on.
    public TransitionResult AdvanceSleep(long cycle, IReadOnlyCollection<string>? heldBases = null)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (cycle < 0) return new(false, "invalid-cycle", _state.Revision);
            if (cycle <= _state.LastSleepCycle) return new(false, "cycle-already-processed", _state.Revision);
            _state.LastSleepCycle = cycle;
            foreach (var state in _state.Upgrades.Where(s => s.Stage == UpgradeStage.Constructing))
            {
                state.LastSleepCycle = cycle;
                // Rain took this night, or the site is held: the build stays where it was.
                if (state.RainDelayed && state.RainDelayedCycle == cycle) continue;
                if (heldBases != null && heldBases.Contains(state.BaseId)) continue;
                state.CompletedCycles++;
                if (state.CompletedCycles >= FindDefinition(state.BaseId, state.UpgradeId).ConstructionCycles)
                {
                    state.Stage = UpgradeStage.Complete;
                    state.RainDelayed = false;
                    state.RainDelayedCycle = 0;
                }
            }
            _state.Revision++;
            return new(true, "sleep-processed", _state.Revision);
        }
    }

    // Host: opens the first night of a running build during the day, because the players did that part of the work
    // themselves. The night count of the save stays where it is, so the coming sleep moves the build on as usual.
    public TransitionResult OpenFirstNight(string baseId, string upgradeId)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            var state = FindState(baseId, upgradeId);
            if (state.Stage != UpgradeStage.Constructing) return new(false, "not-constructing", _state.Revision);
            if (state.CompletedCycles != 0) return new(false, "already-open", _state.Revision);
            if (FindDefinition(baseId, upgradeId).ConstructionCycles < 2) return new(false, "single-night", _state.Revision);
            state.CompletedCycles = 1;
            state.RainDelayed = false;
            state.RainDelayedCycle = 0;
            _state.Revision++;
            return new(true, "first-night-opened", _state.Revision);
        }
    }

    // True while the running build stands without a roof: its current phase is open to rain, or no phase has
    // started and the upgrade is open on the order day.
    public bool IsOpenToRain(string baseId, string upgradeId)
    {
        lock (_gate)
        {
            var state = FindState(baseId, upgradeId);
            if (state.Stage != UpgradeStage.Constructing) return false;
            var definition = FindDefinition(baseId, upgradeId);
            var phase = definition.Phases.LastOrDefault(p => p.AfterSleepCycles <= state.CompletedCycles);
            return phase?.OpenToRain ?? definition.OpenToRainOnOrderDay;
        }
    }

    // Rain costs a build one night, once per build. Call it for the night about to be processed and then
    // call AdvanceSleep for the same cycle: that sleep leaves this build where it is.
    public TransitionResult DelayForRain(string baseId, string upgradeId, long cycle)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (cycle < 0) return new(false, "invalid-cycle", _state.Revision);
            if (cycle <= _state.LastSleepCycle) return new(false, "cycle-already-processed", _state.Revision);
            var state = FindState(baseId, upgradeId);
            if (state.Stage != UpgradeStage.Constructing) return new(false, "not-constructing", _state.Revision);
            if (state.RainDelayed) return new(false, "already-delayed", _state.Revision);
            if (!IsOpenToRain(baseId, upgradeId)) return new(false, "not-open-to-rain", _state.Revision);
            state.RainDelayed = true;
            state.RainDelayedCycle = cycle;
            _state.Revision++;
            return new(true, "rain-delayed", _state.Revision);
        }
    }

    // A tip counts only while its build runs. The id makes a resent tip count once.
    public TransitionResult AddTip(string tipId, string baseId, string upgradeId, int amount)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (string.IsNullOrEmpty(tipId) || amount <= 0 || amount > MaxTip) return new(false, "invalid-amount", _state.Revision);
            if (_state.TipIds.Contains(tipId)) return new(false, "duplicate", _state.Revision);
            if (!_definitions.TryGetValue(baseId, out var b) || !b.Upgrades.Any(u => u.Id == upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            var state = FindState(baseId, upgradeId);
            if (state.Stage != UpgradeStage.Constructing) return new(false, "not-constructing", _state.Revision);
            state.Tips = (int)Math.Min(int.MaxValue, (long)state.Tips + amount);
            _state.TipIds.Add(tipId);
            if (_state.TipIds.Count > MaxTipIds) _state.TipIds.RemoveRange(0, _state.TipIds.Count - MaxTipIds);
            _state.Revision++;
            return new(true, "tipped", _state.Revision);
        }
    }

    // Things the players handed over for this upgrade's story, such as items for a tenant who digs on when he has enough.
    // Any stage counts. The id makes a resent offering count once; it shares the tips' id list.
    public TransitionResult AddOffering(string offeringId, string baseId, string upgradeId, int amount)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (string.IsNullOrEmpty(offeringId) || amount <= 0 || amount > MaxOffering) return new(false, "invalid-amount", _state.Revision);
            if (_state.TipIds.Contains(offeringId)) return new(false, "duplicate", _state.Revision);
            if (!Exists(baseId, upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            var state = FindState(baseId, upgradeId);
            state.Offerings = (int)Math.Min(int.MaxValue, (long)state.Offerings + amount);
            _state.TipIds.Add(offeringId);
            if (_state.TipIds.Count > MaxTipIds) _state.TipIds.RemoveRange(0, _state.TipIds.Count - MaxTipIds);
            _state.Revision++;
            return new(true, "offered", _state.Revision);
        }
    }

    // Debug checks start each case from a known total.
    public TransitionResult SetOfferings(string baseId, string upgradeId, int total)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (total < 0) return new(false, "invalid-amount", _state.Revision);
            if (!Exists(baseId, upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            FindState(baseId, upgradeId).Offerings = total;
            _state.Revision++;
            return new(true, "offerings-set", _state.Revision);
        }
    }

    // Debug checks start each case from a known total.
    public TransitionResult SetTips(string baseId, string upgradeId, int total)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (total < 0) return new(false, "invalid-amount", _state.Revision);
            FindState(baseId, upgradeId).Tips = total;
            _state.Revision++;
            return new(true, "tips-set", _state.Revision);
        }
    }

    // Takes a finished build back so it can be ordered again. Its construction price is returned to the caller for the
    // refund, together with the payer of the latest applied order. Rights stay bought, and a build that a later build
    // needs stays as it is.
    public UndoResult Undo(string baseId, string upgradeId)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (!_definitions.TryGetValue(baseId, out var b) || !b.Upgrades.Any(u => u.Id == upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            var definition = FindDefinition(baseId, upgradeId);
            if (definition.IsPermit) return new(false, "permit-has-no-construction", _state.Revision);
            var state = FindState(baseId, upgradeId);
            if (state.Stage != UpgradeStage.Complete) return new(false, "not-complete", _state.Revision);
            if (b.Upgrades.Any(u => u.Prerequisites.Contains(upgradeId) && FindState(baseId, u.Id).Stage != UpgradeStage.RightsMissing))
                return new(false, "needed-by-later-build", _state.Revision);
            if (_state.Purchases.Any(p => p.Result.Status == PurchaseStatus.PaymentPending && p.Command.BaseId == baseId && p.Command.UpgradeId == upgradeId))
                return new(false, "purchase-pending", _state.Revision);
            int refund = state.ConstructionPaid;
            string payer = _state.Purchases.LastOrDefault(p => p.Result.Status == PurchaseStatus.Applied && p.Command.BaseId == baseId &&
                (p.Command.UpgradeId == upgradeId || p.Covers.Contains(upgradeId)) && p.Command.Kind == PurchaseKind.Construction)?.Command.PayerId ?? "";
            state.Stage = definition.RightsPrice > 0 ? UpgradeStage.RightsOwned : UpgradeStage.RightsMissing;
            state.CompletedCycles = 0;
            state.ConstructionPaid = 0;
            state.Tips = 0;
            state.RainDelayed = false;
            state.RainDelayedCycle = 0;
            _state.Revision++;
            return new(true, "undone", _state.Revision, refund, payer);
        }
    }

    private const int MaxTip = 1_000_000, MaxTipIds = 64, MaxSeenBy = 64, MaxOffering = 10_000, MaxFacts = 256, MaxFactKey = 64;
    public const int MaxPapers = 96;

    // True while a hidden upgrade waits in the world to be found: undiscovered, every prerequisite complete, and
    // RevealAfterSleeps nights processed since the last of them completed.
    public bool IsRevealReady(string baseId, string upgradeId)
    {
        lock (_gate) return RevealReady(baseId, upgradeId);
    }

    // The player found a hidden upgrade; from now on it can be bought and is shown.
    public TransitionResult Discover(string baseId, string upgradeId)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (!Exists(baseId, upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            var definition = FindDefinition(baseId, upgradeId);
            var state = FindState(baseId, upgradeId);
            if (!definition.Hidden) return new(false, "not-hidden", _state.Revision);
            if (state.Discovered) return new(false, "already-discovered", _state.Revision);
            if (!RevealReady(baseId, upgradeId)) return new(false, "not-ready", _state.Revision);
            state.Discovered = true;
            _state.Revision++;
            return new(true, "discovered", _state.Revision);
        }
    }

    // Records that the player was told about the discovery chance of this night, once per sleep cycle.
    public TransitionResult RecordNotice(string baseId, string upgradeId, long cycle)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (cycle < 0) return new(false, "invalid-cycle", _state.Revision);
            if (!Exists(baseId, upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            var state = FindState(baseId, upgradeId);
            if (state.Discovered) return new(false, "already-discovered", _state.Revision);
            if (cycle <= state.NoticeCycle) return new(false, "already-noticed", _state.Revision);
            state.NoticeCycle = cycle;
            _state.Revision++;
            return new(true, "noticed", _state.Revision);
        }
    }

    // Moves the story of a finished upgrade forward; a step it already passed is ignored.
    public TransitionResult AdvanceStory(string baseId, string upgradeId, int step)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (!Exists(baseId, upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            var state = FindState(baseId, upgradeId);
            if (state.Stage != UpgradeStage.Complete) return new(false, "not-complete", _state.Revision);
            if (step <= state.StoryStep) return new(false, "already-at-step", _state.Revision);
            state.StoryStep = step;
            _state.Revision++;
            return new(true, "story-advanced", _state.Revision);
        }
    }

    // Debug checks start the story from a known step, backwards too.
    public TransitionResult SetStory(string baseId, string upgradeId, int step)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (step < 0) return new(false, "invalid-step", _state.Revision);
            FindState(baseId, upgradeId).StoryStep = step;
            _state.Revision++;
            return new(true, "story-set", _state.Revision);
        }
    }

    // A player had the one-time event of this upgrade. Reset clears every player, for debug checks.
    public TransitionResult MarkSeen(string baseId, string upgradeId, string playerId, bool reset = false)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (!Exists(baseId, upgradeId)) return new(false, "unknown-upgrade", _state.Revision);
            var state = FindState(baseId, upgradeId);
            if (reset)
            {
                state.SeenBy.Clear();
                _state.Revision++;
                return new(true, "seen-reset", _state.Revision);
            }
            if (string.IsNullOrWhiteSpace(playerId)) return new(false, "invalid-player", _state.Revision);
            if (state.SeenBy.Contains(playerId)) return new(false, "already-seen", _state.Revision);
            state.SeenBy.Add(playerId);
            if (state.SeenBy.Count > MaxSeenBy) state.SeenBy.RemoveRange(0, state.SeenBy.Count - MaxSeenBy);
            _state.Revision++;
            return new(true, "seen", _state.Revision);
        }
    }

    private bool Exists(string baseId, string upgradeId) =>
        _definitions.TryGetValue(baseId, out var b) && b.Upgrades.Any(u => u.Id == upgradeId);

    private bool RevealReady(string baseId, string upgradeId)
    {
        if (!Exists(baseId, upgradeId)) return false;
        var definition = FindDefinition(baseId, upgradeId);
        if (!definition.Hidden || FindState(baseId, upgradeId).Discovered) return false;
        long last = -1;
        foreach (string prerequisite in definition.Prerequisites)
        {
            var p = FindState(baseId, prerequisite);
            if (p.Stage != UpgradeStage.Complete) return false;
            last = Math.Max(last, p.LastSleepCycle);
        }
        return _state.LastSleepCycle >= last + definition.RevealAfterSleeps;
    }

    // Story facts: named values outside any build. A key nobody set reads as 0 with no players.
    public StoryFact GetFact(string key)
    {
        lock (_gate) return (_state.Facts.FirstOrDefault(f => f.Key == key) ?? new StoryFact { Key = key }).Copy();
    }

    public IReadOnlyList<StoryFact> FactsStartingWith(string prefix)
    {
        lock (_gate) return _state.Facts.Where(f => f.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(f => f.Copy()).ToArray();
    }

    // Host: sets a fact's value, up or down. Setting the value it has already is no change.
    public TransitionResult SetFact(string key, int value)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (string.IsNullOrWhiteSpace(key) || key.Length > MaxFactKey) return new(false, "invalid-key", _state.Revision);
            var fact = FindOrAddFact(key, out string? refused);
            if (fact == null) return new(false, refused!, _state.Revision);
            if (fact.Value == value) return new(false, "unchanged", _state.Revision);
            fact.Value = value;
            _state.Revision++;
            return new(true, "fact-set", _state.Revision);
        }
    }

    // Host: records that a player had a fact. Reset clears every player of that fact, for debug checks.
    public TransitionResult MarkFact(string key, string playerId, bool reset = false)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (string.IsNullOrWhiteSpace(key) || key.Length > MaxFactKey) return new(false, "invalid-key", _state.Revision);
            var fact = FindOrAddFact(key, out string? refused);
            if (fact == null) return new(false, refused!, _state.Revision);
            if (reset)
            {
                fact.Players.Clear();
                _state.Revision++;
                return new(true, "fact-reset", _state.Revision);
            }
            if (string.IsNullOrWhiteSpace(playerId)) return new(false, "invalid-player", _state.Revision);
            if (fact.Players.Contains(playerId)) return new(false, "already-marked", _state.Revision);
            fact.Players.Add(playerId);
            if (fact.Players.Count > MaxSeenBy) fact.Players.RemoveRange(0, fact.Players.Count - MaxSeenBy);
            _state.Revision++;
            return new(true, "fact-marked", _state.Revision);
        }
    }

    public IReadOnlyList<HungPaper> Papers()
    {
        lock (_gate) return _state.Papers.Select(p => p.Copy()).ToArray();
    }

    // Host: a paper goes up on a wall.
    public TransitionResult HangPaper(HungPaper paper)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (paper == null || !ValidPaper(paper)) return new(false, "invalid-paper", _state.Revision);
            if (_state.Papers.Any(p => p.Id == paper.Id)) return new(false, "already-hung", _state.Revision);
            if (_state.Papers.Count >= MaxPapers) return new(false, "too-many-papers", _state.Revision);
            _state.Papers.Add(paper.Copy());
            _state.Revision++;
            return new(true, "paper-hung", _state.Revision);
        }
    }

    // Host: the wall behind a paper is gone, so it lies on the floor below at the given height.
    public TransitionResult DropPaper(string id, float floor)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            var paper = _state.Papers.FirstOrDefault(p => p.Id == id);
            if (paper == null) return new(false, "unknown-paper", _state.Revision);
            if (paper.Lying) return new(false, "already-lying", _state.Revision);
            if (!float.IsFinite(floor)) return new(false, "invalid-paper", _state.Revision);
            paper.Lying = true;
            paper.Y = floor;
            _state.Revision++;
            return new(true, "paper-dropped", _state.Revision);
        }
    }

    // Host: takes a paper down. The removed paper comes back through the out value, so its item can go to the player.
    public TransitionResult TakePaper(string id, out HungPaper? taken)
    {
        lock (_gate)
        {
            taken = null;
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            var paper = _state.Papers.FirstOrDefault(p => p.Id == id);
            if (paper == null) return new(false, "unknown-paper", _state.Revision);
            _state.Papers.Remove(paper);
            taken = paper;
            _state.Revision++;
            return new(true, "paper-taken", _state.Revision);
        }
    }

    private static bool ValidPaper(HungPaper paper) =>
        !string.IsNullOrWhiteSpace(paper.Id) && paper.Id.Length <= MaxFactKey && !string.IsNullOrWhiteSpace(paper.Item) && paper.Item.Length <= MaxFactKey &&
        float.IsFinite(paper.X) && float.IsFinite(paper.Y) && float.IsFinite(paper.Z) && float.IsFinite(paper.Yaw) && float.IsFinite(paper.Roll);

    private StoryFact? FindOrAddFact(string key, out string? refused)
    {
        refused = null;
        var fact = _state.Facts.FirstOrDefault(f => f.Key == key);
        if (fact != null) return fact;
        if (_state.Facts.Count >= MaxFacts)
        {
            refused = "too-many-facts";
            return null;
        }
        fact = new StoryFact { Key = key };
        _state.Facts.Add(fact);
        return fact;
    }

    public BasedState ExportState()
    {
        lock (_gate) return Copy(_state);
    }

    // The state a client receives. Clients only read upgrades; purchase records stay on the host, which
    // answers every payment packet, so snapshots do not grow with them.
    public BasedState ExportSnapshot()
    {
        lock (_gate)
        {
            var snapshot = Copy(_state);
            snapshot.SkipBuildNights = SkipSetting();
            snapshot.Purchases.Clear();
            snapshot.Parked.Clear();
            // Clients only need to know where nobody may build; the objects' save data stays on the host.
            foreach (var job in snapshot.Moves)
            {
                job.Items = job.Items.Select(i => i with { Json = "" }).ToList();
                job.Refs.Clear();
            }
            return snapshot;
        }
    }

    // Clients may restore a validated host snapshot without becoming an authority.
    public void RestoreState(BasedState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var warnings = new List<string>();
        lock (_gate)
        {
            var copy = Copy(state);
            ValidateState(copy, warnings);
            _state = copy;
            _purchaseVersion++;
        }
        foreach (string warning in warnings) MigrationWarning?.Invoke(warning);
    }

    public IReadOnlyList<MoveJob> MoveJobs()
    {
        lock (_gate) return _state.Moves.Select(m => m.Copy()).ToArray();
    }

    // Stores the crew's move of a build, replacing an earlier one of the same build. Host only.
    public TransitionResult PutMoveJob(MoveJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            _state.Moves.RemoveAll(m => m.BaseId == job.BaseId && m.UpgradeId == job.UpgradeId);
            _state.Moves.Add(job.Copy());
            _state.Revision++;
            return new(true, "stored", _state.Revision);
        }
    }

    public TransitionResult RemoveMoveJob(string baseId, string upgradeId)
    {
        lock (_gate)
        {
            if (!_authority.CanMutate) return new(false, "host-required", _state.Revision);
            if (_state.Moves.RemoveAll(m => m.BaseId == baseId && m.UpgradeId == upgradeId) == 0) return new(false, "unknown-move", _state.Revision);
            _state.Revision++;
            return new(true, "removed", _state.Revision);
        }
    }

    public void Reset()
    {
        lock (_gate)
            _state = new BasedState
            {
                Upgrades = _definitions.Values.SelectMany(b => b.Upgrades.Select(u => new UpgradeState { BaseId = b.Id, UpgradeId = u.Id })).ToList()
            };
    }

    // The builds an order of this one covers: itself and every other unfinished build of the site whose prerequisites
    // are finished or covered too. Permits are bought on their own, and an undiscovered hidden build stays hidden.
    public List<string> Bundle(string baseId, string upgradeId)
    {
        lock (_gate)
        {
            var covered = new List<string> { upgradeId };
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (var build in _definitions[baseId].Upgrades)
                {
                    var state = FindState(baseId, build.Id);
                    if (covered.Contains(build.Id) || build.IsPermit || state.Stage == UpgradeStage.Complete || build.Hidden && !state.Discovered) continue;
                    if (!build.Prerequisites.All(p => covered.Contains(p) || FindState(baseId, p).Stage == UpgradeStage.Complete)) continue;
                    covered.Add(build.Id);
                    grew = true;
                }
            }
            return covered;
        }
    }

    // What these builds still cost together: construction, and rights not bought yet.
    public int PriceOf(string baseId, IEnumerable<string> upgradeIds)
    {
        lock (_gate)
            return upgradeIds.Sum(id =>
            {
                var build = FindDefinition(baseId, id);
                return build.ConstructionPrice + (FindState(baseId, id).Stage == UpgradeStage.RightsMissing ? build.RightsPrice : 0);
            });
    }

    private string? CanPurchase(PurchaseCommand command, bool checkReservation)
    {
        if (!_definitions.TryGetValue(command.BaseId, out var baseDefinition)) return "unknown-base";
        var definition = baseDefinition.Upgrades.FirstOrDefault(u => u.Id == command.UpgradeId);
        if (definition == null) return "unknown-upgrade";
        if (!Enum.IsDefined(typeof(PurchaseKind), command.Kind)) return "invalid-purchase-kind";
        if (command.Movers && command.Kind != PurchaseKind.Construction) return "movers-need-construction";
        // The crew moves objects for the length of a build; an order without build nights has none.
        if (command.Movers && SkipsNights) return "movers-need-build-nights";
        var state = FindState(command.BaseId, command.UpgradeId);
        if (definition.Hidden && !state.Discovered) return "not-discovered";
        if (definition.Prerequisites.Any(p => FindState(command.BaseId, p).Stage != UpgradeStage.Complete)) return "prerequisite-incomplete";
        // An upgrade without a rights price is ordered directly; there are no rights to sell for it.
        bool rightsFree = definition.RightsPrice == 0;
        if (command.Kind == PurchaseKind.Rights && rightsFree) return "rights-not-sold";
        if (command.Kind == PurchaseKind.Rights && state.Stage != UpgradeStage.RightsMissing) return "rights-already-owned";
        if (command.Kind == PurchaseKind.Construction && definition.IsPermit) return "permit-has-no-construction";
        if (command.Kind == PurchaseKind.Construction && state.Stage != UpgradeStage.RightsOwned &&
            !(rightsFree && state.Stage == UpgradeStage.RightsMissing)) return "construction-unavailable";
        if (command.Kind == PurchaseKind.Construction && _state.Upgrades.Any(s => s.BaseId == command.BaseId && s.Stage == UpgradeStage.Constructing)) return "construction-active";
        if (checkReservation && _state.Purchases.Any(p => p.Result.Status == PurchaseStatus.PaymentPending && p.Command.BaseId == command.BaseId &&
            (p.Command.UpgradeId == command.UpgradeId || command.Kind == PurchaseKind.Construction && p.Command.Kind == PurchaseKind.Construction))) return "purchase-pending";
        return null;
    }

    // Answers an acknowledgement whose reservation was released or never existed here. Money the payer
    // reports as debited can no longer buy anything, so it goes back. Nothing is stored: the client
    // journal allows one refund per receipt, and a retransmit gets the same answer.
    private PurchaseResult AcknowledgeWithoutRecord(string commandId, PaymentAcknowledgement acknowledgement)
    {
        if (!acknowledgement.Succeeded) return Reject("payment-declined");
        if (string.IsNullOrWhiteSpace(acknowledgement.ReceiptId)) return Reject("receipt-required");
        if (acknowledgement.Amount < 0 || string.IsNullOrWhiteSpace(acknowledgement.PayerId)) return Reject("invalid-payment-acknowledgement");
        if (_state.Purchases.Any(p => p.Result.ReceiptId == acknowledgement.ReceiptId)) return Reject("receipt-already-used");
        return new(PurchaseStatus.RefundRequired, "payment-released", _state.Revision,
            new PaymentRequest(commandId, acknowledgement.PayerId, acknowledgement.Amount), acknowledgement.ReceiptId);
    }

    private PurchaseResult Reject(string reason) => new(PurchaseStatus.Rejected, reason, _state.Revision);
    private UpgradeDefinition FindDefinition(string baseId, string upgradeId) => _definitions[baseId].Upgrades.First(u => u.Id == upgradeId);
    private UpgradeState FindState(string baseId, string upgradeId) => _state.Upgrades.FirstOrDefault(s => s.BaseId == baseId && s.UpgradeId == upgradeId)
        ?? throw new KeyNotFoundException("Unknown upgrade: " + baseId + "/" + upgradeId);

    private static BasedState Copy(BasedState state)
    {
        if (state.Upgrades == null || state.Purchases == null || state.Upgrades.Any(s => s == null) || state.Purchases.Any(p => p == null))
            throw new ArgumentException("State lists must not contain null.");
        return new BasedState
        {
            SchemaVersion = state.SchemaVersion, Revision = state.Revision, LastSleepCycle = state.LastSleepCycle,
            SkipBuildNights = state.SkipBuildNights,
            Upgrades = state.Upgrades.Select(s => s.Copy()).ToList(),
            Parked = (state.Parked ?? new List<UpgradeState>()).Select(s => s?.Copy() ?? throw new ArgumentException("State lists must not contain null.")).ToList(),
            Purchases = state.Purchases.Select(p => p.Copy()).ToList(),
            TipIds = (state.TipIds ?? new List<string>()).ToList(),
            Moves = (state.Moves ?? new List<MoveJob>()).Select(m => m?.Copy() ?? throw new ArgumentException("State lists must not contain null.")).ToList(),
            Facts = (state.Facts ?? new List<StoryFact>()).Select(f => f?.Copy() ?? throw new ArgumentException("State lists must not contain null.")).ToList(),
            Papers = (state.Papers ?? new List<HungPaper>()).Select(p => p?.Copy() ?? throw new ArgumentException("State lists must not contain null.")).ToList()
        };
    }

    // Rejects corrupt data and adapts data that only an older mod version can have written: content that
    // no longer exists and cycle counts that changed. A failed load blocks saving, so those two only warn.
    private void ValidateState(BasedState state, List<string> warnings)
    {
        if (state.SchemaVersion != 1 || state.Revision < 0 || state.LastSleepCycle < -1) throw new ArgumentException("Unsupported or invalid state header.");
        UnparkReturned(state, warnings);
        var keys = new HashSet<(string, string)>();
        foreach (var upgrade in state.Upgrades.ToArray())
        {
            if (!keys.Add((upgrade.BaseId, upgrade.UpgradeId))) throw new ArgumentException("Duplicate saved upgrade.");
            if (!_definitions.TryGetValue(upgrade.BaseId, out var b) || !b.Upgrades.Any(u => u.Id == upgrade.UpgradeId))
            {
                state.Upgrades.Remove(upgrade);
                if (upgrade.HasProgress())
                {
                    state.Parked.Add(upgrade);
                    warnings.Add("Kept saved upgrade without a definition: " + upgrade.BaseId + "/" + upgrade.UpgradeId + " at stage " + upgrade.Stage
                        + ". It is paused until the mod that brings it is back.");
                }
                continue;
            }
            var definition = FindDefinition(upgrade.BaseId, upgrade.UpgradeId);
            if (!Enum.IsDefined(typeof(UpgradeStage), upgrade.Stage) || upgrade.CompletedCycles < 0 ||
                upgrade.RightsPaid < 0 || upgrade.ConstructionPaid < 0 || upgrade.Tips < 0 || upgrade.LastSleepCycle < -1 || upgrade.LastSleepCycle > state.LastSleepCycle)
                throw new ArgumentException("Invalid saved upgrade values.");
            // Construction takes at least one cycle, so zero cannot come from a changed cycle count; a permit completes on payment.
            if (upgrade.Stage == UpgradeStage.Complete && upgrade.CompletedCycles == 0 && !definition.IsPermit ||
                upgrade.Stage < UpgradeStage.Constructing && upgrade.CompletedCycles != 0)
                throw new ArgumentException("Saved phase and completion disagree.");
            if (upgrade.Stage == UpgradeStage.RightsMissing && upgrade.RightsPaid != 0 ||
                upgrade.Stage < UpgradeStage.Constructing && upgrade.ConstructionPaid != 0)
                throw new ArgumentException("Saved payments and ownership disagree.");
            if (upgrade.NoticeCycle < -1 || upgrade.NoticeCycle > state.LastSleepCycle || upgrade.StoryStep < 0)
                throw new ArgumentException("Invalid saved discovery or story values.");
            upgrade.SeenBy ??= new List<string>();
            if (upgrade.SeenBy.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Invalid saved player mark.");
            // Bought before it was hidden, or by an older version: what the player owns was found.
            if (definition.Hidden && !upgrade.Discovered && upgrade.Stage != UpgradeStage.RightsMissing)
            {
                warnings.Add("Marked " + upgrade.BaseId + "/" + upgrade.UpgradeId + " as discovered: it was bought at stage " + upgrade.Stage + ".");
                upgrade.Discovered = true;
            }
            AdaptCycleCount(upgrade, definition, warnings);
            if (upgrade.RainDelayed && upgrade.Stage != UpgradeStage.Constructing)
            {
                warnings.Add("Cleared the rain delay of " + upgrade.BaseId + "/" + upgrade.UpgradeId + ": it is not under construction.");
                upgrade.RainDelayed = false;
                upgrade.RainDelayedCycle = 0;
            }
        }
        foreach (var job in state.Moves.ToArray())
        {
            if (string.IsNullOrWhiteSpace(job.BaseId) || string.IsNullOrWhiteSpace(job.UpgradeId) || job.Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Guid)) ||
                job.Refs.Any(r => r == null) || job.Grids.Any(string.IsNullOrWhiteSpace) || job.Surfaces.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Invalid saved crew move.");
            if (state.Moves.Count(m => m.BaseId == job.BaseId && m.UpgradeId == job.UpgradeId) > 1) throw new ArgumentException("Duplicate saved crew move.");
            // The objects stay even when their build is gone from the mod: the host puts them back as for a finished build.
            if (!keys.Contains((job.BaseId, job.UpgradeId)))
                warnings.Add("Saved crew move of " + job.BaseId + "/" + job.UpgradeId + " has no build any more; its " + job.Items.Count + " object(s) go back at once.");
        }
        var factKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in state.Facts)
        {
            if (string.IsNullOrWhiteSpace(fact.Key) || fact.Key.Length > MaxFactKey || fact.Players.Any(string.IsNullOrWhiteSpace) || fact.Players.Count > MaxSeenBy)
                throw new ArgumentException("Invalid saved story fact.");
            if (!factKeys.Add(fact.Key)) throw new ArgumentException("Duplicate saved story fact.");
        }
        if (state.Facts.Count > MaxFacts) throw new ArgumentException("Too many saved story facts.");
        // A paper is decoration: a broken one is dropped with a warning and never blocks the save.
        var paperIds = new HashSet<string>(StringComparer.Ordinal);
        int badPapers = state.Papers.RemoveAll(p => !ValidPaper(p) || !paperIds.Add(p.Id));
        if (badPapers > 0) warnings.Add("Dropped " + badPapers + " saved wall paper(s) with invalid values.");
        if (state.Papers.Count > MaxPapers)
        {
            warnings.Add("Dropped " + (state.Papers.Count - MaxPapers) + " saved wall paper(s) over the limit of " + MaxPapers + ".");
            state.Papers.RemoveRange(MaxPapers, state.Papers.Count - MaxPapers);
        }
        foreach (var b in _definitions.Values)
            foreach (var definition in b.Upgrades)
                if (!keys.Contains((b.Id, definition.Id)))
                    state.Upgrades.Add(new UpgradeState { BaseId = b.Id, UpgradeId = definition.Id });
        if (state.Upgrades.Where(s => s.Stage == UpgradeStage.Constructing).GroupBy(s => s.BaseId).Any(g => g.Count() > 1))
            throw new ArgumentException("Saved state has simultaneous construction at one base.");
        foreach (var upgrade in state.Upgrades.Where(u => u.Stage != UpgradeStage.RightsMissing))
            foreach (string prerequisite in FindDefinition(upgrade.BaseId, upgrade.UpgradeId).Prerequisites)
                if (!state.Upgrades.Any(u => u.BaseId == upgrade.BaseId && u.UpgradeId == prerequisite && u.Stage == UpgradeStage.Complete))
                    warnings.Add("Kept saved upgrade " + upgrade.BaseId + "/" + upgrade.UpgradeId + " although its prerequisite " + prerequisite + " is incomplete.");
        int rejections = state.Purchases.RemoveAll(p => p.Result?.Status == PurchaseStatus.Rejected);
        if (rejections > 0) warnings.Add("Dropped " + rejections + " stored purchase rejection(s) from an older save.");
        var commands = new HashSet<string>(StringComparer.Ordinal);
        var receipts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in state.Purchases.ToArray())
        {
            if (record.Command == null || record.Result == null || string.IsNullOrWhiteSpace(record.Command.CommandId) ||
                string.IsNullOrWhiteSpace(record.Command.PayerId) || !commands.Add(record.Command.CommandId) || !Enum.IsDefined(typeof(PurchaseStatus), record.Result.Status))
                throw new ArgumentException("Invalid saved purchase.");
            if (record.Result.Revision < 0 || record.Result.Revision > state.Revision) throw new ArgumentException("Invalid saved purchase revision.");
            if (record.Result.ReceiptId != null && !receipts.Add(record.Result.ReceiptId)) throw new ArgumentException("Duplicate saved payment receipt.");
            if (record.Result.Status == PurchaseStatus.PaymentPending || record.Result.Status == PurchaseStatus.RefundRequired)
            {
                var payment = record.Result.Payment;
                if (payment == null || payment.CommandId != record.Command.CommandId || payment.Amount < 0 || string.IsNullOrWhiteSpace(payment.PayerId))
                    throw new ArgumentException("Invalid saved pending payment.");
            }
            // A pending reservation on removed content can never complete. Its late acknowledgement is
            // refunded like any released command, and a stored refund needs no definition to finish.
            if (record.Result.Status == PurchaseStatus.PaymentPending &&
                (!_definitions.TryGetValue(record.Command.BaseId, out var target) || !target.Upgrades.Any(u => u.Id == record.Command.UpgradeId)))
            {
                warnings.Add("Released saved payment for removed content: " + record.Command.CommandId + ".");
                state.Purchases.Remove(record);
            }
        }
        var pending = state.Purchases.Where(p => p.Result.Status == PurchaseStatus.PaymentPending).ToArray();
        if (pending.Where(p => p.Command.Kind == PurchaseKind.Construction).GroupBy(p => p.Command.BaseId).Any(g => g.Count() > 1) ||
            pending.GroupBy(p => (p.Command.BaseId, p.Command.UpgradeId)).Any(g => g.Count() > 1))
            throw new ArgumentException("Conflicting saved reservations.");
    }

    private bool Known(UpgradeState upgrade) =>
        _definitions.TryGetValue(upgrade.BaseId, out var b) && b.Upgrades.Any(u => u.Id == upgrade.UpgradeId);

    // Puts parked builds back whose definition is here again. An entry of the same build that a session without a
    // definition left in the live list holds nothing the parked one lacks.
    private void UnparkReturned(BasedState state, List<string> warnings)
    {
        foreach (var parked in state.Parked.ToArray())
        {
            string name = parked.BaseId + "/" + parked.UpgradeId;
            if (state.Parked.Any(p => p != parked && p.BaseId == parked.BaseId && p.UpgradeId == parked.UpgradeId))
                throw new ArgumentException("Duplicate paused upgrade " + name + ".");
            var live = state.Upgrades.FirstOrDefault(u => u.BaseId == parked.BaseId && u.UpgradeId == parked.UpgradeId);
            if (!Known(parked))
            {
                if (live == null) { warnings.Add("Saved upgrade " + name + " stays paused at stage " + parked.Stage + ": nothing defines it."); continue; }
                state.Upgrades.Remove(live);
                continue;
            }
            state.Parked.Remove(parked);
            if (live != null)
            {
                if (live.HasProgress()) { warnings.Add("Paused upgrade " + name + " was started again without it; the running one stays."); continue; }
                state.Upgrades.Remove(live);
            }
            // Another build was ordered at the base while this one was gone. Its money is spent, so it is not lost.
            if (parked.Stage == UpgradeStage.Constructing &&
                state.Upgrades.Any(u => u.BaseId == parked.BaseId && u.Stage == UpgradeStage.Constructing && Known(u)))
            {
                parked.Stage = UpgradeStage.Complete;
                parked.CompletedCycles = Math.Max(1, FindDefinition(parked.BaseId, parked.UpgradeId).ConstructionCycles);
                parked.RainDelayed = false;
                parked.RainDelayedCycle = 0;
                warnings.Add("Paused upgrade " + name + " is back and completes at once: another build runs at its base.");
            }
            else warnings.Add("Paused upgrade " + name + " is back at stage " + parked.Stage + ".");
            state.Upgrades.Add(parked);
        }
    }

    private static void AdaptCycleCount(UpgradeState upgrade, UpgradeDefinition definition, List<string> warnings)
    {
        string key = upgrade.BaseId + "/" + upgrade.UpgradeId;
        if (upgrade.Stage == UpgradeStage.Complete && upgrade.CompletedCycles != definition.ConstructionCycles)
        {
            warnings.Add("Saved upgrade " + key + " stays complete; its cycle count changed from " + upgrade.CompletedCycles + " to " + definition.ConstructionCycles + ".");
            upgrade.CompletedCycles = definition.ConstructionCycles;
        }
        else if (upgrade.Stage == UpgradeStage.Constructing && upgrade.CompletedCycles >= definition.ConstructionCycles)
        {
            warnings.Add("Saved upgrade " + key + " completes on load; its cycle count changed to " + definition.ConstructionCycles + ".");
            upgrade.Stage = UpgradeStage.Complete;
            upgrade.CompletedCycles = definition.ConstructionCycles;
        }
    }
}
