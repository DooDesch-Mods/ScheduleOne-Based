using Based.Core;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The favours Mr. Vance asks for between the chapters: his toenails (trimmers at his feet, a jar with the day on his shelf), the
// letters from 1994 on the table on Donna's porch (he eats them and reads the names), the harvest in the west arm at night, five trash bags
// and the tooth he leaves in his bucket. The host records each as a story milestone ("nails", "mail", "harvest", "trash",
// "tooth" requests); the places and the scenes run on every peer for its own player.
internal static class VanceFavours
{
    // ---- ids and text -------------------------------------------------------------------------------------------------

    internal const string TrimmersId = "trimmers", TrashBagId = "trashbag";
    internal const string KeyNailsDay = "vance.nailsday";
    internal const int TrashNeeded = 5;

    internal const string PromptNails = "Cut his toenails", PromptNailsNeedTrimmers = "Cut his toenails (hold the trimmers)";
    internal const string PromptLetters = "Take the letters", PromptHarvest = "Watch him harvest", PromptTooth = "Take the tooth";
    internal const string ChoiceLetters = "Give him the letters", ChoiceTrash = "Feed him trash bags";
    internal const string LineHungry = "I'm hungry, landlord. Five trash bags. I don't care where from.";
    internal const string LineLettersReply = "Mm. Paper. Salt and glue. Hester Crowe. Obadiah Pike. Lenora Quist. Tobias Wren. Little Dolores Marsh. Everybody's here. Nobody's home.";
    internal const string LineTrashReply = "Mmm. Plastic, wet, years. Thank you, landlord. More. More.";
    internal const string LineTrashFull = "That's five. I'm full. I'm never full. Look in my bucket in the morning.";
    internal const string LineNails1 = "Ahh. Careful, landlord. They hold the roots.";
    internal const string LineNails2 = "Third row of my shelf. Today's date. I'm particular.";
    internal const string LineHarvest1 = "Watch.";
    internal const string LineHarvest2 = "Wall Sweat. Tastes of every Tuesday.";
    internal const string LineHarvest3 = "Spoon Dust. Off the old spoon.";
    internal const string LineHarvest4 = "Cave Candy. It grows where I sleep. I don't.";
    internal const string LineHarvest5 = "One each. Don't thank me. Pay me.";
    internal const string NoticeNoRoom = "No room in your pockets.";
    internal const string LineDonnaLetters = "Found a box of old mail for Room One in the back. Five envelopes, all from ninety-four. Not my mail, not my postage. It's on the porch table. Take it to your tenant before the damp gets it.";

    // ---- places -----------------------------------------------------------------------------------------------------

    // The floor in front of his kneeling place, where the player comes from.
    private static readonly Vector3 FeetAt = MotelVance.Spot + new Vector3(0f, 0f, -.5f);
    // The office is a closed shell with a door to knock on, so the letters lie outside it, on the round table on its porch.
    private static readonly Vector3 LettersAt = new(-57.62f, 1.753f, 72.2f);
    // The office door, where Donna answers a knock, and the spot in the west arm where he waits at night.
    private static readonly Vector3 DonnaAt = new(-58.9f, 1.8f, 76.32f);
    private static readonly Vector3 HarvestAt = new(-47.5f, -7.5f, 92.3f);
    private const float ShelfTop = -1.1f + .015f, ShelfZ = 86.05f;
    private const int NailsBoard = 2, NailsPlace = 8;
    private const float Near = 60f;

    private enum Spot { Feet, Letters, Harvest, Tooth, NailJar }

    private sealed class Placed
    {
        public GameObject Root = null!;
        public InteractableObject? Talk;
    }

    private static readonly Dictionary<Spot, Placed> Built = new();
    private static readonly HashSet<Spot> Forced = new();
    private static readonly List<Object> Assets = new();
    private static bool _listening, _asking, _figureFailed;
    private static float _nextSlow;
    private static GameObject? _figure;
    private static Shader? _lit;
    private static int _nailJarDay = -1;

    // ---- inventory helpers (this peer's player) ------------------------------------------------------------------

    internal static int Count(string id)
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return 0;
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        int total = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            var item = slots[i]?.ItemInstance;
            if (item != null && item.ID == id) total += item.Quantity;
        }
        return total;
    }

    /// <summary>Takes up to <paramref name="count"/> of an item out of the inventory; returns how many left it.</summary>
    internal static int Remove(string id, int count)
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists || count <= 0) return 0;
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        int left = count;
        for (int i = 0; i < slots.Count && left > 0; i++)
        {
            var slot = slots[i];
            var item = slot?.ItemInstance;
            if (slot == null || item == null || item.ID != id || item.Quantity <= 0) continue;
            int take = Math.Min(left, item.Quantity);
            slot.ChangeQuantity(-take);
            left -= take;
        }
        return count - left;
    }

    internal static bool HasRoom(string id, int quantity)
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return false;
        var definition = Il2CppScheduleOne.Registry.GetItem(id);
        return definition != null && PlayerSingleton<PlayerInventory>.Instance.CanItemFitInInventory(definition.GetDefaultInstance(quantity), quantity);
    }

    internal static bool Give(string id, int quantity)
    {
        var definition = Il2CppScheduleOne.Registry.GetItem(id);
        if (definition == null)
        {
            Mod.Error("Vance favours: the item " + id + " is not registered.");
            return false;
        }
        if (!PlayerSingleton<PlayerInventory>.InstanceExists)
        {
            Mod.Error("Vance favours: no player inventory to give " + id + " to.");
            return false;
        }
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        var instance = definition.GetDefaultInstance(quantity);
        if (!inventory.CanItemFitInInventory(instance, quantity))
        {
            Mod.Warn("Vance favours: no room for " + quantity + " x " + id + ".");
            return false;
        }
        inventory.AddItemToInventory(instance);
        VanceJuiceMoments.Find(id);
        Mod.Log("Vance favours: " + quantity + " x " + id + " added to the inventory.");
        return true;
    }

    private static string? Held => PlayerSingleton<PlayerInventory>.InstanceExists ? PlayerSingleton<PlayerInventory>.Instance.equippedSlot?.ItemInstance?.ID : null;

    // ---- host: requests and the morning ------------------------------------------------------------------------------

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceJournal.Points["donna"] = DonnaAt;
        VanceJournal.Points["letters"] = LettersAt;
        VanceJournal.Points["harvest"] = HarvestAt;
        VanceStory.Handle("nails", HostNails);
        VanceStory.Handle("mail", HostMail);
        VanceStory.Handle("harvest", HostHarvest);
        VanceStory.Handle("trash", HostTrash);
        VanceStory.Handle("tooth", HostTooth);
    }

    private static (bool Ok, string Reason) Refuse(string kind, string player, string reason)
    {
        Mod.Log("Vance favours: '" + kind + "' for " + player + " refused: " + reason + ".");
        return (false, reason);
    }

    private static (bool Ok, string Reason) HostNails(int peer, string player, int arg)
    {
        if (!VanceStory.RentTold) return Refuse("nails", player, "rent-not-told");
        if (MotelTunnel.Finished() < 2) return Refuse("nails", player, "tunnel-stage-2-not-done");
        if (VanceStory.Has(VanceStory.Milestone.Nails)) return Refuse("nails", player, "done-already");
        // The jar's label carries the day, so every peer draws the same one.
        VanceStory.HostSet(KeyNailsDay, Math.Max(0, VanceStory.Day) + 1, "the day his nails were cut");
        return VanceStory.HostMark(VanceStory.Milestone.Nails, "his nails were cut by " + player) ? (true, "cut") : (false, "not-recorded");
    }

    private static (bool Ok, string Reason) HostMail(int peer, string player, int arg)
    {
        if (!VanceStory.Opened(2)) return Refuse("mail", player, "chapter-closed");
        if (!VanceStory.Has(VanceStory.Milestone.MailOut)) return Refuse("mail", player, "no-letters-yet");
        if (VanceStory.Has(VanceStory.Milestone.Mail)) return Refuse("mail", player, "done-already");
        return VanceStory.HostMark(VanceStory.Milestone.Mail, "the letters were eaten by way of " + player) ? (true, "eaten") : (false, "not-recorded");
    }

    private static (bool Ok, string Reason) HostHarvest(int peer, string player, int arg)
    {
        if (!VanceStory.Opened(2)) return Refuse("harvest", player, "chapter-closed");
        if (!VanceStory.Night()) return Refuse("harvest", player, "not-night");
        if (VanceStory.Has(VanceStory.Milestone.Harvest)) return Refuse("harvest", player, "done-already");
        return VanceStory.HostMark(VanceStory.Milestone.Harvest, "the harvest watched by " + player) ? (true, "harvested") : (false, "not-recorded");
    }

    // arg = bags offered; the host takes what he still wants and answers "fed:<n>".
    private static (bool Ok, string Reason) HostTrash(int peer, string player, int arg)
    {
        if (VanceStory.Chapter < 4) return Refuse("trash", player, "chapter-closed");
        if (VanceStory.Has(VanceStory.Milestone.Trash)) return Refuse("trash", player, "done-already");
        if (arg < 1) return Refuse("trash", player, "no-bags");
        int have = VanceStory.TrashFed;
        int fed = Math.Min(arg, TrashNeeded - have);
        if (fed < 1) return Refuse("trash", player, "full");
        if (!VanceStory.HostSet(VanceStory.KeyTrash, have + fed, player + " fed him " + fed + " bag(s)")) return Refuse("trash", player, "not-recorded");
        if (have + fed >= TrashNeeded) VanceStory.HostMark(VanceStory.Milestone.Trash, "five trash bags eaten");
        return (true, "fed:" + fed);
    }

    private static (bool Ok, string Reason) HostTooth(int peer, string player, int arg)
    {
        if (!VanceStory.Has(VanceStory.Milestone.Tooth)) return Refuse("tooth", player, "no-tooth-yet");
        if (VanceStory.Has(VanceStory.Milestone.ToothTaken)) return Refuse("tooth", player, "taken-already");
        return VanceStory.HostMark(VanceStory.Milestone.ToothTaken, "the tooth was taken by " + player) ? (true, "taken") : (false, "not-recorded");
    }

    // Host, after a sleep: once chapter 2 stands, Donna texts about the letters and they lie on her porch.
    internal static void SleepEnded()
    {
        if (!NativeBus.IsHost) return;
        if (VanceStory.Chapter < 2 || VanceStory.Has(VanceStory.Milestone.MailOut)) return;
        var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == MotelDefinition.BaseId);
        if (site == null)
        {
            Mod.Warn("Vance favours: Donna's text about the letters could not go out, the motel site is not registered.");
            return;
        }
        Secrets.VendorText(site, LineDonnaLetters, "text about the letters from 1994");
        VanceStory.HostMark(VanceStory.Milestone.MailOut, "Donna found the letters for Room One");
    }

    // ---- his talk: offers and lines ----------------------------------------------------------------------------------

    internal static IEnumerable<string> ChoiceIds => new[] { "VANCE_LETTERS", "VANCE_TRASH" };

    /// <summary>The demand he makes in chapter 4 until he was fed; null otherwise.</summary>
    internal static string? DemandLine() =>
        VanceStory.Chapter >= 4 && !VanceStory.Has(VanceStory.Milestone.Trash) ? Text.T(LineHungry) : null;

    internal static IEnumerable<VanceHangouts.Offer> Offers()
    {
        if (VanceStory.Has(VanceStory.Milestone.MailOut) && !VanceStory.Has(VanceStory.Milestone.Mail) && Count(VanceQuestItems.Letters) > 0)
            yield return new VanceHangouts.Offer("VANCE_LETTERS", ChoiceLetters, "LETTERS", Text.T(LineLettersReply), GiveLetters);
        if (VanceStory.Chapter >= 4 && !VanceStory.Has(VanceStory.Milestone.Trash) && Count(TrashBagId) > 0)
        {
            bool full = Count(TrashBagId) >= TrashNeeded - VanceStory.TrashFed;
            yield return new VanceHangouts.Offer("VANCE_TRASH", ChoiceTrash, "TRASH", Text.T(full ? LineTrashFull : LineTrashReply), FeedTrash);
        }
    }

    /// <summary>Changes with the offers above, so his talk is rebuilt when the player picks up letters or bags.</summary>
    internal static int TalkKey()
    {
        int key = 0;
        if (VanceStory.Has(VanceStory.Milestone.MailOut) && !VanceStory.Has(VanceStory.Milestone.Mail) && Count(VanceQuestItems.Letters) > 0) key |= 1;
        if (VanceStory.Chapter >= 4 && !VanceStory.Has(VanceStory.Milestone.Trash))
        {
            int bags = Count(TrashBagId);
            key |= bags > 0 ? 2 : 0;
            key |= (Math.Min(bags, 5) + (VanceStory.TrashFed << 3)) << 2;
        }
        return key;
    }

    private static void GiveLetters()
    {
        VanceStory.Request("mail", 0, (ok, reason) =>
        {
            if (!ok)
            {
                Mod.Warn("Vance favours: the host did not take the letters (" + reason + ").");
                return;
            }
            int removed = Remove(VanceQuestItems.Letters, 1);
            VanceSounds.Play(VanceSounds.Kind.Chew, .6f);
            VanceJuiceMoments.Fed(trash: false);
            Mod.Log("Vance favours: he ate the letters (" + removed + " taken from the inventory).");
        });
    }

    private static void FeedTrash()
    {
        int offered = Math.Min(Count(TrashBagId), TrashNeeded - VanceStory.TrashFed);
        if (offered < 1)
        {
            Mod.Log("Vance favours: no bags to feed him.");
            return;
        }
        VanceStory.Request("trash", offered, (ok, reason) =>
        {
            if (!ok)
            {
                Mod.Warn("Vance favours: the host did not take the bags (" + reason + ").");
                return;
            }
            int fed = reason.StartsWith("fed:", StringComparison.Ordinal) && int.TryParse(reason.Substring(4), out int n) ? n : offered;
            int removed = Remove(TrashBagId, fed);
            VanceSounds.Play(VanceSounds.Kind.Chew, .7f);
            VanceJuiceMoments.Fed(trash: true);
            Mod.Log("Vance favours: he ate " + removed + " trash bag(s); the host counts " + (VanceStory.TrashFed) + " of " + TrashNeeded + ".");
        });
    }

    // ---- the places in the world (every peer) --------------------------------------------------------------------------

    private static bool Wanted(Spot spot) => Forced.Contains(spot) || spot switch
    {
        Spot.Feet => VanceStory.RentTold && MotelTunnel.Finished() >= 2 && !VanceStory.Has(VanceStory.Milestone.Nails),
        Spot.Letters => VanceStory.Has(VanceStory.Milestone.MailOut) && !VanceStory.Has(VanceStory.Milestone.Mail) && Count(VanceQuestItems.Letters) == 0,
        Spot.Harvest => VanceStory.Opened(2) && !VanceStory.Has(VanceStory.Milestone.Harvest) && VanceStory.Night(),
        Spot.Tooth => VanceStory.Has(VanceStory.Milestone.Tooth) && !VanceStory.Has(VanceStory.Milestone.ToothTaken),
        _ => VanceStory.Has(VanceStory.Milestone.Nails)
    };

    private static Vector3 Where(Spot spot) => spot switch
    {
        Spot.Feet => VanceNails.Toes ?? FeetAt,
        Spot.Letters => LettersAt,
        Spot.Harvest => HarvestAt,
        Spot.Tooth => MotelTunnel.BucketAt,
        _ => new Vector3(-70.6f + NailsPlace * .133f, ShelfTop + .05f, ShelfZ + MotelCellar.NorthShift + .12f)
    };

    internal static void Tick()
    {
        VanceTweens.Tick();
        VanceNails.Tick();
        KeepFeet();
        if (Time.unscaledTime < _nextSlow) return;
        _nextSlow = Time.unscaledTime + 1f;
        var player = Player.Local;
        foreach (Spot spot in Enum.GetValues(typeof(Spot)))
        {
            bool built = Built.TryGetValue(spot, out var placed) && placed.Root != null;
            bool near = player != null && Vector3.Distance(player.transform.position, Where(spot)) < Near;
            bool wanted = false;
            try { wanted = Wanted(spot); }
            catch (Exception error) { Mod.Warn("Vance favours: " + spot + " could not read its state: " + error.Message); }
            // The nail jar is rebuilt when the day on its label changed.
            if (built && spot == Spot.NailJar && _nailJarDay != Mod.Engine.GetFact(KeyNailsDay).Value) wanted = false;
            if (built && (!wanted || !near)) Remove(spot, !wanted ? "not wanted now" : "the player is far away");
            else if (!built && wanted && near && !VanceScene.Active) BuildSpot(spot);
        }
    }

    private static void BuildSpot(Spot spot)
    {
        _lit ??= Shader.Find("Universal Render Pipeline/Lit");
        if (_lit == null)
        {
            VanceStory.WarnOnce("favours-lit", "Vance favours: the URP Lit shader is not loaded; no favour place is built.");
            return;
        }
        try
        {
            switch (spot)
            {
                case Spot.Feet: BuildFeet(); break;
                case Spot.Letters: BuildLetters(); break;
                case Spot.Harvest: BuildHarvest(); break;
                case Spot.Tooth: BuildTooth(); break;
                default: BuildNailJar(); break;
            }
        }
        catch (Exception error)
        {
            Mod.Error("Vance favours: " + spot + " could not be built: " + error);
            if (Built.TryGetValue(spot, out var broken) && broken.Root != null) Object.Destroy(broken.Root);
            Built.Remove(spot);
        }
    }

    private static void Remove(Spot spot, string why)
    {
        if (!Built.TryGetValue(spot, out var placed)) return;
        Built.Remove(spot);
        if (placed.Root != null) Object.Destroy(placed.Root);
        if (spot == Spot.Harvest) _figure = null;
        if (spot == Spot.NailJar) MotelVanceCorner.ShelfJar(NailsBoard, NailsPlace, true);
        Mod.Log("Vance favours: " + spot + " removed (" + why + ").");
    }

    // A box on the layer doors use, with an interaction; the hover callback names the prompt and says whether it works.
    private static Placed Trigger(Spot spot, string name, Vector3 centre, Vector3 size, Func<(string Text, bool Usable)> hover, Action use, float range = 2.4f)
    {
        var root = new GameObject("Based_VanceFavour_" + name);
        root.transform.position = centre;
        int doorLayer = LayerMask.NameToLayer("Door");
        root.layer = doorLayer >= 0 ? doorLayer : 0;
        var box = root.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        var talk = root.AddComponent<InteractableObject>();
        talk.MaxInteractionRange = range;
        talk.SetMessage(hover().Text);
        talk.onHovered.AddListener((UnityAction)(() =>
        {
            var (text, usable) = hover();
            talk.SetMessage(text);
            talk.SetInteractableState(usable ? InteractableObject.EInteractableState.Default : InteractableObject.EInteractableState.Invalid);
        }));
        talk.onInteractStart.AddListener((UnityAction)(() =>
        {
            try { use(); }
            catch (Exception error) { Mod.Error("Vance favours: " + name + " failed: " + error); }
        }));
        var placed = new Placed { Root = root, Talk = talk };
        Built[spot] = placed;
        return placed;
    }

    private static Material Lit(string name, Color colour, float smoothness)
    {
        var material = new Material(_lit!) { name = name };
        material.SetColor("_BaseColor", colour);
        material.SetFloat("_Smoothness", smoothness);
        Assets.Add(material);
        return material;
    }

    // ---- toenails ---------------------------------------------------------------------------------------------------

    private static void BuildFeet()
    {
        var placed = Trigger(Spot.Feet, "Feet", FeetNow, new Vector3(.6f, .34f, .56f),
            () => Held != TrimmersId && !Forced.Contains(Spot.Feet) ? (Text.T(PromptNailsNeedTrimmers), false) : (Text.T(PromptNails), !MotelVanceModel.Posing),
            () =>
            {
                if (Held != TrimmersId && !Forced.Contains(Spot.Feet))
                {
                    Mod.Log("Vance favours: the toenails wait for the trimmers; the player holds " + (Held ?? "nothing") + ".");
                    return;
                }
                if (MotelVanceModel.Posing)
                {
                    Mod.Log("Vance favours: he does not stand yet; the toenails wait.");
                    return;
                }
                CutNails();
            });
        // His own body has an interaction round his legs; at his toes the feet win.
        placed.Talk!.Priority = 10;
        Mod.Log("Vance favours: his feet are a place to cut at " + FeetNow + ".");
    }

    // The middle of the box over his toes; the fixed floor place only stands in while he has no model of his own.
    private static Vector3 FeetNow => (VanceNails.Toes ?? FeetAt) + new Vector3(0f, .12f, 0f);

    // The box goes with his feet: he turns to whoever comes near.
    private static void KeepFeet()
    {
        if (!Built.TryGetValue(Spot.Feet, out var placed) || placed.Root == null) return;
        var at = FeetNow;
        if ((placed.Root.transform.position - at).sqrMagnitude < .0004f) return;
        placed.Root.transform.position = at;
        if (MotelVanceModel.Facing is { } facing) placed.Root.transform.rotation = Quaternion.LookRotation(facing);
    }

    internal static bool CutNails()
    {
        void Record()
        {
            Mod.Log("Vance favours: the nails are cut; asking the host.");
            VanceStory.Request("nails", 0, (ok, reason) =>
            {
                if (!ok) Mod.Warn("Vance favours: the host did not record the nails (" + reason + ").");
            });
        }
        if (VanceNails.Ready) return VanceNails.Begin(Text.T(LineNails1), Text.T(LineNails2), Record);
        Mod.Warn("Vance favours: he has no nails to cut by hand; the favour counts as done.");
        Record();
        return true;
    }

    // His clippings in a jar on the shelf, with the day on its label.
    private static void BuildNailJar()
    {
        int day = Mod.Engine.GetFact(KeyNailsDay).Value;
        if (!MotelVanceCorner.ShelfReady)
        {
            VanceStory.WarnOnce("nailjar-shelf", "Vance favours: the shelf is not built yet; the nail jar waits.");
            return;
        }
        var root = new GameObject("Based_VanceFavour_NailJar");
        var at = Where(Spot.NailJar);
        root.transform.position = at;
        var label = NailLabel(day);
        Assets.Add(label);
        var jar = MotelVanceCorner.QuestJar(root.transform, at + new Vector3(0f, -.05f, 0f), label, "nails", new Color(.86f, .8f, .6f));
        if (jar == null)
        {
            Object.Destroy(root);
            VanceStory.WarnOnce("nailjar-model", "Vance favours: the jar model is missing; no nail jar stands on the shelf.");
            return;
        }
        MotelVanceCorner.ShelfJar(NailsBoard, NailsPlace, false);
        _nailJarDay = day;
        Built[Spot.NailJar] = new Placed { Root = root };
        Mod.Log("Vance favours: the nail jar stands on the shelf, label day " + (day - 1) + ".");
    }

    // 5 x 7 glyphs of the letters and digits a jar label needs.
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['N'] = new[] { "X...X", "XX..X", "X.X.X", "X..XX", "X...X", "X...X", "X...X" },
        ['A'] = new[] { ".XXX.", "X...X", "X...X", "XXXXX", "X...X", "X...X", "X...X" },
        ['I'] = new[] { "XXXXX", "..X..", "..X..", "..X..", "..X..", "..X..", "XXXXX" },
        ['L'] = new[] { "X....", "X....", "X....", "X....", "X....", "X....", "XXXXX" },
        ['S'] = new[] { ".XXXX", "X....", "X....", ".XXX.", "....X", "....X", "XXXX." },
        ['D'] = new[] { "XXXX.", "X...X", "X...X", "X...X", "X...X", "X...X", "XXXX." },
        ['Y'] = new[] { "X...X", "X...X", ".X.X.", "..X..", "..X..", "..X..", "..X.." },
        ['0'] = new[] { ".XXX.", "X...X", "X..XX", "X.X.X", "XX..X", "X...X", ".XXX." },
        ['1'] = new[] { "..X..", ".XX..", "..X..", "..X..", "..X..", "..X..", ".XXX." },
        ['2'] = new[] { ".XXX.", "X...X", "....X", "...X.", "..X..", ".X...", "XXXXX" },
        ['3'] = new[] { "XXXX.", "....X", "....X", ".XXX.", "....X", "....X", "XXXX." },
        ['4'] = new[] { "...X.", "..XX.", ".X.X.", "X..X.", "XXXXX", "...X.", "...X." },
        ['5'] = new[] { "XXXXX", "X....", "XXXX.", "....X", "....X", "X...X", ".XXX." },
        ['6'] = new[] { ".XXX.", "X....", "X....", "XXXX.", "X...X", "X...X", ".XXX." },
        ['7'] = new[] { "XXXXX", "....X", "...X.", "..X..", ".X...", ".X...", ".X..." },
        ['8'] = new[] { ".XXX.", "X...X", "X...X", ".XXX.", "X...X", "X...X", ".XXX." },
        ['9'] = new[] { ".XXX.", "X...X", "X...X", ".XXXX", "....X", "....X", ".XXX." }
    };

    // A label like the shelf's other labels: a yellowed paper with the word, "DAY" and the number in dark ink.
    private static Texture2D NailLabel(int dayPlusOne)
    {
        const int W = 85, H = 102;
        var px = new Color32[W * H];
        var rng = new System.Random(dayPlusOne);
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            float edge = Mathf.Min(Mathf.Min(x, W - 1 - x), Mathf.Min(y, H - 1 - y)) / 9f;
            float shade = Mathf.Lerp(.8f, 1f, Mathf.Clamp01(edge)) * (.94f + (float)rng.NextDouble() * .06f);
            px[y * W + x] = new Color32((byte)(214 * shade), (byte)(198 * shade), (byte)(150 * shade), 255);
        }
        void Draw(string text, int scale, int baseY)
        {
            int width = text.Length * (5 * scale + scale) - scale;
            int x0 = (W - width) / 2;
            for (int c = 0; c < text.Length; c++)
            {
                if (!Glyphs.TryGetValue(text[c], out var rows)) continue;
                for (int row = 0; row < 7; row++)
                for (int col = 0; col < 5; col++)
                {
                    if (rows[row][col] != 'X') continue;
                    for (int dy = 0; dy < scale; dy++)
                    for (int dx = 0; dx < scale; dx++)
                    {
                        int x = x0 + c * (5 * scale + scale) + col * scale + dx;
                        int y = baseY + (6 - row) * scale + dy;
                        if (x >= 0 && x < W && y >= 0 && y < H) px[y * W + x] = new Color32(48, 33, 22, 255);
                    }
                }
            }
        }
        Draw("NAILS", 2, 74);
        Draw("DAY", 3, 44);
        Draw(Math.Max(0, dayPlusOne - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 3, 16);
        var texture = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "nails-" + dayPlusOne, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(px);
        texture.Apply();
        return texture;
    }

    // ---- the letters on Donna's porch ----------------------------------------------------------------------------------

    private static void BuildLetters()
    {
        var placed = Trigger(Spot.Letters, "Letters", LettersAt + new Vector3(0f, .1f, 0f), new Vector3(.5f, .25f, .4f),
            () => (Text.T(PromptLetters), true), TakeLetters, 2.6f);
        // Five envelopes from 1994 fanned out (Bob model with addresses and stamps); plain cards when it is missing.
        var fan = VanceTripKit.Model("21_envelopes", placed.Root.transform, new Vector3(0f, -.098f, 0f), Quaternion.identity, 1.3f);
        if (fan != null)
        {
            foreach (var r in fan.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Mod.Log("Vance favours: the five letters lie at " + LettersAt + ".");
            return;
        }
        var paper = Lit("Based_VanceLetterPaper", new Color(.84f, .78f, .6f), .05f);
        var seal = Lit("Based_VanceLetterSeal", new Color(.55f, .08f, .06f), .3f);
        for (int i = 0; i < 5; i++)
        {
            var envelope = GameObject.CreatePrimitive(PrimitiveType.Cube);
            envelope.name = "Envelope" + i;
            Object.Destroy(envelope.GetComponent<Collider>());
            envelope.transform.SetParent(placed.Root.transform, false);
            envelope.transform.localPosition = new Vector3(i * .012f - .03f, i * .0035f - .095f, (i % 2 == 0 ? 1 : -1) * .01f);
            envelope.transform.localRotation = Quaternion.Euler(0f, i * 17f - 30f, 0f);
            envelope.transform.localScale = new Vector3(.22f, .003f, .12f);
            var renderer = envelope.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = paper;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var stamp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stamp.name = "Seal";
            Object.Destroy(stamp.GetComponent<Collider>());
            stamp.transform.SetParent(envelope.transform, false);
            stamp.transform.localPosition = new Vector3(.3f, 1.2f, -.1f);
            stamp.transform.localScale = new Vector3(.12f, 1f, .2f);
            stamp.GetComponent<MeshRenderer>().sharedMaterial = seal;
        }
        Mod.Log("Vance favours: the five letters lie at " + LettersAt + ".");
    }

    private static void TakeLetters()
    {
        if (Count(VanceQuestItems.Letters) > 0)
        {
            Mod.Log("Vance favours: the player carries the letters already.");
            return;
        }
        if (!HasRoom(VanceQuestItems.Letters, 1))
        {
            Notices.Send(Text.T("Donna's porch"), Text.T(NoticeNoRoom), null, 5f, false);
            return;
        }
        if (Give(VanceQuestItems.Letters, 1)) Remove(Spot.Letters, "taken by this player");
    }

    // ---- the harvest --------------------------------------------------------------------------------------------------

    private static void BuildHarvest()
    {
        var spot = HarvestAt;
        string floor = "no floor found, using y " + spot.y.ToString("0.00");
        if (Physics.Raycast(new Vector3(spot.x, spot.y + 1.5f, spot.z), Vector3.down, out RaycastHit hit, 3.5f, ~0, QueryTriggerInteraction.Ignore))
        {
            spot = hit.point;
            floor = "floor at y " + hit.point.y.ToString("0.00");
        }
        var placed = Trigger(Spot.Harvest, "Harvest", spot + new Vector3(0f, 1f, 0f), new Vector3(1.4f, 2f, 1.4f),
            () => (Text.T(PromptHarvest), !VanceScene.Active), () => Harvest(spot), 3.2f);
        _figure = CloneFigure(placed.Root.transform, spot);
        // A stub of candle beside him: the west arm has no light of its own, so without it the harvest is not seen.
        var candle = VanceTripKit.Lamp(placed.Root.transform, "HarvestCandle", Vector3.zero, new Color(1f, .72f, .42f), 7f, 1.6f);
        candle.transform.position = spot + new Vector3(.6f, .5f, .4f);
        Mod.Log("Vance favours: he waits in the west arm at " + spot + " (" + floor + ", figure " + (_figure != null ? "built" : "missing") + ").");
    }

    // His own avatar, copied: the NPC stays in the cellar, the copy kneels in the sewer. Null when his avatar cannot be copied.
    private static GameObject? CloneFigure(Transform parent, Vector3 at)
    {
        try
        {
            var source = MotelVance.Native?.Avatar != null ? MotelVance.Native.Avatar.gameObject : null;
            if (source == null)
            {
                if (!_figureFailed) Mod.Warn("Vance favours: his avatar is not there; the harvest has no figure.");
                _figureFailed = true;
                return null;
            }
            var clone = Object.Instantiate(source);
            clone.name = "Based_VanceHarvestFigure";
            clone.transform.SetParent(parent, true);
            clone.transform.position = at;
            clone.transform.rotation = Quaternion.identity;
            // The applicators read a parent link that Instantiate does not copy; they are off before their Start runs.
            foreach (var applicator in clone.GetComponentsInChildren<Il2CppScheduleOne.Core.Avatar.AttachmentColorApplicator>(true)) applicator.enabled = false;
            clone.SetActive(true);
            var avatar = clone.GetComponent<Il2CppScheduleOne.AvatarFramework.Avatar>() ?? clone.GetComponentInChildren<Il2CppScheduleOne.AvatarFramework.Avatar>(true);
            if (avatar != null)
            {
                avatar.CancelInvoke("UpdateAnimationActive");
                avatar.SetVisible(true);
            }
            var impostor = clone.GetComponentInChildren<Il2CppScheduleOne.Avatar.Impostors.AvatarImpostor>(true);
            if (impostor != null) impostor.gameObject.SetActive(false);
            var look = clone.GetComponentInChildren<Il2CppScheduleOne.AvatarFramework.Animation.AvatarLookController>(true);
            if (look != null) look.enabled = false;
            var steps = clone.GetComponentInChildren<Il2CppScheduleOne.AvatarFramework.Animation.AvatarFootstepDetector>(true);
            if (steps != null) steps.enabled = false;
            foreach (var collider in clone.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            var animation = clone.GetComponentInChildren<Il2CppScheduleOne.AvatarFramework.Animation.AvatarAnimation>(true);
            if (animation != null) animation.SetCrouched(true);
            return clone;
        }
        catch (Exception error)
        {
            Mod.Error("Vance favours: his figure could not be copied for the harvest: " + error);
            return null;
        }
    }

    internal static bool Harvest(Vector3 spot)
    {
        var figure = _figure;
        var player = PlayerSingleton<PlayerCamera>.InstanceExists ? PlayerSingleton<PlayerCamera>.Instance.transform.position : spot + new Vector3(0f, 1.6f, 3f);
        var toPlayer = player - spot;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude < .01f) toPlayer = Vector3.back;
        toPlayer.Normalize();
        // The nearest wall within reach, for him to lick; the spot itself when there is none.
        var wall = spot;
        float best = 4.5f;
        foreach (var direction in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            if (Physics.Raycast(spot + Vector3.up * 1f, direction, out RaycastHit hit, best, ~0, QueryTriggerInteraction.Ignore) && hit.distance > .5f)
            {
                best = hit.distance;
                wall = hit.point - direction * .45f;
                wall.y = spot.y;
            }
        var toWall = wall - spot;
        toWall.y = 0f;
        var wallFacing = toWall.sqrMagnitude > .01f ? Quaternion.LookRotation(toWall.normalized) : Quaternion.LookRotation(-toPlayer);
        var faceUs = Quaternion.LookRotation(toPlayer);
        var eye = player;
        eye.y = spot.y + 1.3f;
        var look = spot + new Vector3(0f, .9f, 0f);

        void Tween(Vector3 to, Quaternion rot, float seconds)
        {
            if (figure != null) VanceTweens.Move(figure.transform, to, rot, seconds);
        }
        void Break(float power)
        {
            VanceSounds.Play(VanceSounds.Kind.Crack, .6f);
            VanceJuiceMoments.Snap(wall, power);
        }
        if (figure != null) figure.transform.rotation = faceUs;
        var beats = new List<VanceScene.Beat>
        {
            new(.9f, () => VanceScene.Subtitle(Text.T(LineHarvest1), 1.8f)),
            new(2.0f, () => Tween(wall, wallFacing, 1.6f)),
            new(3.8f, () => { VanceScene.Subtitle(Text.T(LineHarvest2), 3.4f); VanceSounds.Play(VanceSounds.Kind.Lick, .8f); VanceJuiceMoments.Lick(); }),
            new(5.3f, () => { VanceSounds.Play(VanceSounds.Kind.Lick, .7f); VanceJuiceMoments.Lick(); }),
            new(6.4f, () => { VanceSounds.Play(VanceSounds.Kind.Spit, .9f); VanceJuiceMoments.Spit(wall); }),
            new(7.2f, () => Tween(spot, faceUs, 1.2f)),
            new(8.6f, () => { VanceScene.Subtitle(Text.T(LineHarvest3), 3.4f); VanceSounds.Play(VanceSounds.Kind.Scrape, .8f); VanceJuiceMoments.ScrapeWall(wall); }),
            new(9.7f, () => { VanceSounds.Play(VanceSounds.Kind.Scrape, .7f); VanceJuiceMoments.ScrapeWall(wall); }),
            new(11.6f, () => { VanceScene.Subtitle(Text.T(LineHarvest4), 3.4f); Break(.6f); }),
            new(12.2f, () => Break(.8f)),
            new(12.8f, () => Break(1.2f)),
            new(14.6f, () => VanceScene.Subtitle(Text.T(LineHarvest5), 3.2f))
        };
        return VanceScene.Begin("harvest", eye, look, .8f, beats, 17.5f, why =>
        {
            Mod.Log("Vance favours: the harvest is over (" + why + "); asking the host.");
            VanceStory.Request("harvest", 0, (ok, reason) =>
            {
                if (!ok)
                {
                    Mod.Warn("Vance favours: the host did not record the harvest (" + reason + ").");
                    return;
                }
                foreach (string ware in MotelVanceWares.Ids)
                    if (!Give(ware, 1)) Mod.Error("Vance favours: the harvest's " + ware + " could not be put in the inventory.");
            });
        });
    }

    // ---- the tooth ----------------------------------------------------------------------------------------------------

    private static void BuildTooth()
    {
        var at = MotelTunnel.BucketAt + new Vector3(0f, .5f, 0f);
        var placed = Trigger(Spot.Tooth, "Tooth", at, new Vector3(.34f, .22f, .34f), () => (Text.T(PromptTooth), true), TakeTooth, 2.4f);
        var model = SecretDAssets.Spawn("corner", "tooth_molar", placed.Root.transform, MotelTunnel.BucketAt + new Vector3(0f, .38f, 0f),
            Quaternion.Euler(80f, 20f, 0f), Vector3.one * 1.6f);
        if (model == null)
        {
            var tooth = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            tooth.name = "Tooth";
            Object.Destroy(tooth.GetComponent<Collider>());
            tooth.transform.SetParent(placed.Root.transform, false);
            tooth.transform.position = MotelTunnel.BucketAt + new Vector3(0f, .4f, 0f);
            tooth.transform.localScale = new Vector3(.025f, .018f, .025f);
            tooth.GetComponent<MeshRenderer>().sharedMaterial = Lit("Based_VanceTooth", new Color(.9f, .86f, .7f), .6f);
            Mod.Warn("Vance favours: the tooth model is missing; a capsule lies in his bucket.");
        }
        else foreach (var r in model.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Mod.Log("Vance favours: a tooth lies in his bucket at " + MotelTunnel.BucketAt + ".");
    }

    private static void TakeTooth()
    {
        if (_asking) return;
        if (!HasRoom(VanceQuestItems.Tooth, 1))
        {
            Notices.Send(Text.T("Mr. Vance's bucket"), Text.T(NoticeNoRoom), null, 5f, false);
            return;
        }
        _asking = true;
        VanceStory.Request("tooth", 0, (ok, reason) =>
        {
            _asking = false;
            if (!ok)
            {
                Mod.Warn("Vance favours: the host did not give the tooth (" + reason + ").");
                return;
            }
            VanceJuiceMoments.ToothOut();
            Give(VanceQuestItems.Tooth, 1);
            Remove(Spot.Tooth, "taken by this player");
        });
    }

    // ---- misc -----------------------------------------------------------------------------------------------------------

    internal static void Reset()
    {
        foreach (var placed in Built.Values) if (placed.Root != null) Object.Destroy(placed.Root);
        Built.Clear();
        Forced.Clear();
        foreach (var asset in Assets) if (asset != null) Object.Destroy(asset);
        Assets.Clear();
        VanceTweens.Reset();
        VanceNails.Reset();
        _figure = null;
        _figureFailed = false;
        _asking = false;
        _nailJarDay = -1;
        _nextSlow = 0f;
        _lit = null;
    }

    internal static string Describe() =>
        "favour: places " + (Built.Count == 0 ? "none" : string.Join(", ", Built.Select(b => b.Key.ToString()))) + ", nails " + VanceStory.Has(VanceStory.Milestone.Nails)
        + ", letters out " + VanceStory.Has(VanceStory.Milestone.MailOut) + " eaten " + VanceStory.Has(VanceStory.Milestone.Mail) + " (carried " + Count(VanceQuestItems.Letters) + ")"
        + ", harvest " + VanceStory.Has(VanceStory.Milestone.Harvest) + ", trash " + VanceStory.TrashFed + "/" + TrashNeeded + " (carried " + Count(TrashBagId) + ")"
        + ", tooth " + VanceStory.Has(VanceStory.Milestone.Tooth) + "/" + VanceStory.Has(VanceStory.Milestone.ToothTaken) + ", " + VanceScene.Describe();

#if DEBUG
    // baseddiag site=motelroom favour [status | show <feet|letters|harvest|tooth|nailjar|clear> | nails | harvest | give <trimmers|bags|letters|tooth> [n] | letters | trash <n> | tooth | mailout | where]
    internal static string Debug(List<string> args)
    {
        string sub = args.Count > 1 ? args[1].ToLowerInvariant() : "status";
        switch (sub)
        {
            case "status":
                return Describe();
            case "show":
            {
                string which = args.Count > 2 ? args[2].ToLowerInvariant() : "";
                if (which == "clear")
                {
                    Forced.Clear();
                    foreach (var spot in Built.Keys.ToArray()) Remove(spot, "console clear");
                    return "favour show: cleared";
                }
                if (!Enum.TryParse(which, true, out Spot target)) throw new ArgumentException("favour show <feet|letters|harvest|tooth|nailjar|clear>");
                Forced.Add(target);
                _lit ??= Shader.Find("Universal Render Pipeline/Lit");
                if (!Built.ContainsKey(target)) BuildSpot(target);
                return "favour show " + target + ": " + Describe();
            }
            case "nails":
                return "favour nails: " + (CutNails() ? "started" : "not started");
            case "stop":
                // What Escape does: leaves the scene that runs, with everything done so far kept.
                VanceScene.End("console");
                return "favour stop: " + VanceScene.Describe();
            case "nail":
                return "favour nail: " + VanceNails.DebugClick(args.Count > 2 && int.TryParse(args[2], out int nail) ? nail : -1);
            case "harvest":
                return "favour harvest: " + (Harvest(Built.TryGetValue(Spot.Harvest, out var h) && h.Root != null ? h.Root.transform.position - new Vector3(0f, 1f, 0f) : HarvestAt) ? "started" : "not started");
            case "give":
            {
                string what = args.Count > 2 ? args[2].ToLowerInvariant() : "";
                int n = args.Count > 3 && int.TryParse(args[3], out int parsed) ? parsed : 1;
                string id = what switch
                {
                    "trimmers" => TrimmersId,
                    "bags" => TrashBagId,
                    "letters" => VanceQuestItems.Letters,
                    "tooth" => VanceQuestItems.Tooth,
                    _ => throw new ArgumentException("favour give <trimmers|bags|letters|tooth> [n]")
                };
                return "favour give " + id + " x" + n + ": " + (Give(id, n) ? "added" : "failed");
            }
            case "take":
                TakeLetters();
                return "favour take: the letters were taken";
            case "letters":
                GiveLetters();
                return "favour letters: asked";
            case "trash":
            {
                int n = args.Count > 2 && int.TryParse(args[2], out int parsed) ? parsed : 1;
                VanceStory.Request("trash", n, (ok, reason) => Mod.Log("baseddiag: favour trash " + n + ": " + (ok ? "yes " : "no ") + reason));
                return "favour trash: asked for " + n;
            }
            case "tooth":
                TakeTooth();
                return "favour tooth: asked";
            case "mailout":
                SleepEnded();
                return "favour mailout: ran the morning step";
            case "where":
                return "favour where: " + VanceNails.Describe() + " feet " + FeetNow + ", letters " + LettersAt + ", harvest " + HarvestAt + ", bucket " + MotelTunnel.BucketAt + ", nail jar " + Where(Spot.NailJar);
            default:
                throw new ArgumentException("favour [status | show <place|clear> | nails | nail <0-9> | harvest | give <what> [n] | letters | trash <n> | tooth | mailout | where]");
        }
    }
#endif
}

// A few moves of props over time, for the figure of the harvest.
internal static class VanceTweens
{
    private sealed class Move_
    {
        public Transform Target = null!;
        public Vector3 From, To;
        public Quaternion FromRot, ToRot;
        public float Start, Seconds;
    }

    private static readonly List<Move_> Active = new();

    internal static void Move(Transform target, Vector3 to, Quaternion rotation, float seconds)
    {
        Active.RemoveAll(m => m.Target == target);
        Active.Add(new Move_ { Target = target, From = target.position, To = to, FromRot = target.rotation, ToRot = rotation, Start = Time.unscaledTime, Seconds = Mathf.Max(.01f, seconds) });
    }

    internal static void Tick()
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var m = Active[i];
            if (m.Target == null)
            {
                Active.RemoveAt(i);
                continue;
            }
            float t = Mathf.Clamp01((Time.unscaledTime - m.Start) / m.Seconds);
            float eased = t * t * (3f - 2f * t);
            m.Target.position = Vector3.Lerp(m.From, m.To, eased);
            m.Target.rotation = Quaternion.Slerp(m.FromRot, m.ToRot, eased);
            if (t >= 1f) Active.RemoveAt(i);
        }
    }

    internal static void Reset() => Active.Clear();
}
