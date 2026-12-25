using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.World;

namespace Settlement.Game.Debug;

/// <summary>
/// Factions stage Ф4 through the window: a fair, a loan and its repayment, protection, an order, a demand
/// of tribute, a guest on the map, and a forest planted anew. A part of the whole autotest; alone:
/// godot --path game -- --autotest --deals [--shots=DIR]
/// </summary>
public partial class AutoTest
{
    private async Task DealsAlone()
    {
        await Frames(5);
        await ClickButton("menu:new");
        await Frames(5);
        _s = _main.Sim.World.Map.StartPosition;
        _main.Sim.Clock.Pause();
        await Deals();
    }

    private async Task Deals()
    {
        var (hud, sim) = (_main.Hud, _main.Sim);
        var world = sim.World;
        var d = world.Defs.Diplomacy;
        var day = (int)(world.Defs.Calendar.SecondsPerDay * 10);
        var coins = world.Defs.Trade.Currency;
        if (!sim.Clock.IsPaused) await TapKey(Key.Space);
        double Now() => sim.GameSeconds / world.Defs.Calendar.SecondsPerDay;
        Faction With(string deal) => world.Diplomacy.Factions.First(f => DiplomacyRules.Def(world, f).Deals.Contains(deal) || deal == "invite" && !DealRules.GuestUnderway(world, f));
        var store = world.Storages().First().Storage;
        // Friends with everyone, stores with room, food and coins; raids would only be in the way.
        var (threats, needed) = (world.ThreatsEnabled, new[] { ("bread", 90), (coins, 120) });
        world.ThreatsEnabled = false;
        void Prepare()
        {
            foreach (var f in world.Diplomacy.Factions)
            {
                if (f.Stance == Stance.War) DiplomacyRules.MakePeace(world, f);
                FactionLore.Remember(world, f, DeedKind.Gift, 50 - f.Attitude, coins, 1);
                f.Wealth = Math.Max(f.Wealth, 300);
            }
            foreach (var (goods, n) in needed)
                if (world.StockTotal(goods) < n && store.Add(goods, n - world.StockTotal(goods)) == 0)
                {
                    foreach (var r in new[] { "stone", "wood", "grain" }) store.TakeUnreserved(r, 60);
                    store.Add(goods, n - world.StockTotal(goods));
                }
        }

        // Sends an embassy by the window and brings it home at once; false when it could not set out.
        async Task<bool> Errand(string deal, string shot, string words)
        {
            Prepare();
            var f = With(deal);
            await ClickButton($"dip:f:{f.Id}");
            await ClickButton("dip:about"); // a fresh form
            await ClickButton("dip:embassy");
            await Frames(3);
            await ClickButton("dip:goal:" + deal);
            await Frames(18);
            Check($"the page of embassies tells of the deal: {deal}", hud.Diplomacy.EmbassyText.Contains(words) && hud.Diplomacy.EmbassyText.Contains("погодяться"), hud.Diplomacy.EmbassyText);
            await Shot(shot);
            await ClickButton("dip:send");
            await Step();
            var e = world.Diplomacy.Embassies.FirstOrDefault(x => x.Faction == f.Id);
            if (e is null) { Fail($"the embassy sets out: {deal}", hud.StatusLabel.Text); return false; }
            return await StepUntil(() =>
            {
                if (e.Phase != EmbassyPhase.Gathering) (e.Rolls, e.End) = (99, Math.Min(e.End, Now() + 0.05));
                return !world.Diplomacy.Embassies.Contains(e);
            }, day * 5) && world.AwayCount == 0;
        }

        // Whoever is still on the road from an earlier errand comes home first.
        await StepUntil(() =>
        {
            foreach (var e in world.Diplomacy.Embassies.Where(e => e.Phase is not (EmbassyPhase.Gathering or EmbassyPhase.Held))) (e.Rolls, e.End) = (99, Math.Min(e.End, Now() + 0.05));
            return world.Diplomacy.Embassies.Count == 0;
        }, day * 5);
        await ClickButton("diplomacy");
        await Frames(5);
        var lender = With("loan");
        await ClickButton($"dip:f:{lender.Id}");
        await ClickButton("dip:about");
        await Frames(5);
        Check("the page of a faction tells what it deals in", hud.Diplomacy.Text.Contains("Ярмарок") && hud.Diplomacy.Text.Contains("Позичає") && hud.Diplomacy.Text.Contains("шле на поміч"), hud.Diplomacy.Text);
        await ClickButton("dip:embassy");
        await Frames(5);
        Check("only its own deals are offered", hud.Buttons["dip:goal:fair"].IsVisibleInTree() && !hud.Buttons["dip:goal:order"].IsVisibleInTree() && !hud.Buttons["dip:goal:protection"].IsVisibleInTree());

        var before = 0;
        if (await Errand("loan", "36a_loan", "повернути"))
        {
            await ClickButton("dip:about");
            await Frames(18);
            before = world.StockTotal(coins);
            var owed = DealRules.Owed(lender);
            Check("a loan is brought home and the debt is shown", owed > 0 && hud.Buttons["dip:repay"].IsVisibleInTree() && hud.Diplomacy.Text.Contains("Ваш борг"), hud.Diplomacy.Text);
            await Shot("36b_debt");
            await ClickButton("dip:repay");
            await Step();
            await Frames(18);
            Check("the debt is paid back by a button", lender.Loan is null && world.StockTotal(coins) == before - owed && !hud.Buttons["dip:repay"].IsVisibleInTree(), $"{before} - {owed}: {world.StockTotal(coins)}");
        }
        if (await Errand("fair", "36c_fair", "монет"))
            Check("goods are sold at the fair", !DealRules.Free(world, lender, EmbassyPurpose.Fair, world.Day) && lender.Deeds.Any(x => x.Kind == DeedKind.Trade));
        var smith = With("order");
        var craft = DiplomacyRules.Def(world, smith).Crafts[0];
        var had = world.StockTotal(craft);
        if (await Errand("order", "36d_order", "Майстри працюють"))
            Check("things made to order are brought home", world.StockTotal(craft) > had, $"{craft}: {had} -> {world.StockTotal(craft)}");
        if (await Errand("learn", "36e_learn", "Вчиться"))
            Check("one of the people knows the herbs now", world.Settlers.Any(x => x.Herbalist));
        if (await Errand("protection", "36f_protection", "Захисник лише один"))
        {
            await ClickButton("dip:about");
            await Frames(18);
            var on = DealRules.Protector(world) == With("protection") && hud.Diplomacy.Text.Contains("Захищає вас") && hud.Buttons["dip:unprotect"].IsVisibleInTree();
            await ClickButton("dip:unprotect");
            await Step();
            Check("protection is taken and given up", on && DealRules.Protector(world) is null, hud.Diplomacy.Text);
        }

        // Stage Ф5: a wedding, an invited specialist, a truce with the thieves.
        var people = world.SettlerCount;
        if (await Errand("marriage", "36l_wedding", "Одружиться"))
        {
            var kin = With("marriage");
            await ClickButton("dip:about");
            await Frames(18);
            Check("a wedding brings a new settler and a bond with the faction", world.SettlerCount == people + 1 && kin.Kin is not null && hud.Diplomacy.ReasonsText.Contains("Ви родичі"), hud.Diplomacy.ReasonsText);
        }
        var invited = With("invite");
        if (await Errand("invite", "36m_invite", "приїде на"))
            Check("an invited specialist is on the way", DealRules.GuestUnderway(world, invited));
        if (await Errand("truce", "36n_truce", "без крадіжок"))
        {
            await ClickButton("dip:about");
            await Frames(18);
            Check("the thieves are paid off", !DealRules.Prowls(world, With("truce")) && hud.Diplomacy.Text.Contains("Відкуп сплачено"), hud.Diplomacy.Text);
            await Shot("36o_brotherhood");
        }

        // Refugees are let in; the horde is refused and sets out.
        var (monks, horde) = (world.Diplomacy.Factions.First(f => DiplomacyRules.Def(world, f).Merciful), world.Diplomacy.Factions.First(f => DiplomacyRules.Def(world, f).Horde));
        world.Diplomacy.Requests.Clear();
        world.Diplomacy.Offers.Clear();
        world.Diplomacy.Requests.Add(new DiplomaticRequest { Id = world.Diplomacy.NextId++, Faction = monks.Id, Kind = RequestKind.Refugees, Amount = 2, Until = world.Day + 3 });
        world.Diplomacy.Requests.Add(new DiplomaticRequest { Id = world.Diplomacy.NextId++, Faction = horde.Id, Kind = RequestKind.Tribute, Resource = d.Deals.HordeResource, Amount = DealRules.HordeDemand(world), Until = world.Day + 3 });
        await ClickButton($"dip:f:{horde.Id}");
        await Frames(18);
        await Shot("36p_horde_and_refugees");
        var listed = hud.Diplomacy.AppealsText.Contains("прийняти біженців") && hud.Diplomacy.AppealsText.Contains(world.Defs.Resource(d.Deals.HordeResource).Name);
        // The horde would take something else for the grain.
        await ClickButton("dip:pay1");
        await Frames(18);
        Check("the horde haggles: other goods for the grain", hud.Diplomacy.AppealsText.Contains(world.Defs.Resource(d.Deals.HordeAccepts[0]).Name) && !hud.Buttons["dip:pay0"].IsVisibleInTree(), hud.Diplomacy.AppealsText);
        await ClickButton("dip:pay1");
        await ClickButton("dip:pay1");
        await ClickButton("dip:pay1");
        await Frames(18);
        people = world.SettlerCount;
        await ClickButton("dip:yes0");
        await Step();
        await Frames(18);
        Check("refugees are listed and let in by a button", listed && world.SettlerCount == people + 2, $"{people} -> {world.SettlerCount}; {hud.Diplomacy.AppealsText}");
        world.ThreatsEnabled = true;
        await ClickButton("dip:no0");
        await Step();
        world.ThreatsEnabled = false;
        await Frames(18);
        Check("the horde refused comes for its due, without a war", horde.Stance == Stance.Peace && world.Diplomacy.Journeys.Any(j => j.Kind == PartyKind.Band && j.Faction == horde.Id) && hud.Diplomacy.Text.Contains("Загін по відкуп"), hud.Diplomacy.Text);
        await Shot("36q_horde_on_the_way");
        world.Diplomacy.Journeys.RemoveAll(j => j.Kind == PartyKind.Band);

        // A demand of tribute among the appeals, refused.
        var baron = world.Diplomacy.Factions.First(f => DiplomacyRules.Def(world, f).DemandsTribute);
        world.Diplomacy.Requests.Clear();
        world.Diplomacy.Offers.Clear();
        world.Diplomacy.Requests.Add(new DiplomaticRequest { Id = world.Diplomacy.NextId++, Faction = baron.Id, Kind = RequestKind.Tribute, Resource = coins, Amount = DealRules.Tribute(world), Until = world.Day + 3 });
        await Frames(18);
        var asked = hud.Diplomacy.AppealsText.Contains("вимагає данину");
        await Shot("36g_tribute");
        await ClickButton("dip:no0");
        await Step();
        Check("a demand of tribute is shown and can be refused", asked && baron.Deeds.Any(x => x.Kind == DeedKind.TributeRefused) && baron.Stance == Stance.Peace, hud.Diplomacy.AppealsText);

        // A guest from a friendly faction walks in, is drawn and helps.
        Prepare();
        var host = smith;
        world.Diplomacy.Journeys.Add(new Journey
        {
            Faction = host.Id, Kind = PartyKind.Guest, Count = 1, From = host.Capital.Position, To = WorldMapRules.PlayerPlace(world.Defs), ToPlayer = true, StartDay = world.Day - 1, ArrivesDay = world.Day + 1,
        });
        await Frames(18);
        await Shot("36h_guest_on_the_way");
        await ClickButton("diplomacy");
        Party? guest = null;
        var stays = await StepUntil(() => (guest = world.Diplomacy.Parties.FirstOrDefault(p => p is { Kind: PartyKind.Guest, Phase: PartyPhase.Staying } && p.Faction == host.Id)) is not null, day * 5);
        Check("a specialist of a friendly faction comes to stay", stays && DealRules.Guests(world).Any());
        if (guest is not null)
        {
            await Step(300);
            await BringFromUnderPanels(guest.Position);
            await Frames(3);
            var view = _main.WorldView.GetPartyView(guest.Id);
            Check("the guest is a figure of its faction's race", view is { People.Count: 1 } && view.Caption.StartsWith("Майстер-коваль") && view.People[0].Race.Id == DiplomacyRules.Def(world, host).Race, view?.Caption ?? "no view");
            await ClickButton("tool:select");
            await ClickWorld(guest.Position);
            await Frames(18);
            if (_main.Tools.SelectedParty == guest.Id) Check("the guest tells how it helps", hud.InfoText.Contains("гостює"), hud.InfoText);
            else GD.Print("  note: somebody stood before the guest");
            await Shot("36i_guest");
            await CancelTool();
            var leaves = await StepUntil(() => world.Diplomacy.Parties.All(p => p.Id != guest.Id), day * (d.Deals.GuestStayDays + 3));
            Check("the guest goes home when its days are over", leaves);
        }

        // The forest is planted anew where it was felled.
        Settlement.Simulation.Buildings.Building? Hut() => world.Buildings.LastOrDefault(b => b.DefId == "woodcutter");
        if (FindWoodcutterSpot(world) is { } spot)
        {
            foreach (var goods in new[] { "wood", "stone" })
            {
                store.TakeUnreserved("grain", 40);
                if (world.StockTotal(goods) < 40) store.Add(goods, 40);
            }
            sim.Enqueue(new PlaceBuildingCommand("woodcutter", spot, 0));
            await Step();
        }
        var hut = Hut();
        var ready = hut is not null && await StepUntil(() => world.IsComplete(hut.Id), day * 3);
        if (!ready) { Fail("a woodcutter to plant a forest", Activities(world)); return; }
        await SelectBuilding(world, hut!);
        await ClickButton("replant");
        await Step();
        await Frames(18);
        var state = world.GetState(hut!.Id)!;
        Check("a woodcutter is told to plant", state.Replant && hud.Buttons["replant"].ButtonPressed);
        await Shot("36j_replant");
        await CancelTool();
        state.StockLimit = null;
        state.Priority = 5;
        var map = world.Map;
        List<(int X, int Y)> Young() => [.. Enumerable.Range(0, map.Width * map.Height).Select(i => (X: i % map.Width, Y: i / map.Width)).Where(c => map.Deposits.HasSapling(c.X, c.Y))];
        var planted = await StepUntil(() =>
        {
            store.TakeUnreserved("wood", Math.Max(0, world.StockTotal("wood") - 60));
            return Young().Count >= 3;
        }, day * 5);
        var young = Young();
        Check("young trees are planted where the old ones were felled", planted, $"{young.Count}; {state.Status}; {Activities(world)}");
        if (young.Count > 0)
        {
            var at = map.CellCenter(young[0].X, young[0].Y);
            await BringFromUnderPanels(at);
            await Frames(3);
            await StepUntil(() => Now() - Math.Floor(Now()) is > 0.4 and < 0.6, day); // by daylight
            _main.WorldView.Flora.Flush();
            var species = _main.WorldView.Flora.Look!.Sapling;
            var half = new Vec2(map.CellSize, map.CellSize);
            Check("and are drawn", _main.WorldView.Flora.InstancesIn(new Settlement.Core.Geometry.Aabb(at.X - half.X, at.Y - half.Y, at.X + half.X, at.Y + half.Y)).Any(p => p.Species == species));
            for (var i = 0; i < 4; i++) await Wheel(GetViewport().GetVisibleRect().Size / 2, MouseButton.WheelUp);
            await Shot("36k_young_forest");
            for (var i = 0; i < 4; i++) await Wheel(GetViewport().GetVisibleRect().Size / 2, MouseButton.WheelDown);
        }

        // A grove is marked by two clicks and unmarked by two more.
        (Vec2 A, Vec2 B)? bare = null;
        for (var r = 6.0; r < 60 && bare is null; r += 3)
            for (var a = 0; a < 16 && bare is null; a++)
            {
                var p = world.Map.StartPosition + new Vec2(Math.Cos(a * Math.PI / 8), Math.Sin(a * Math.PI / 8)) * r;
                if (world.GroveCells(p, p + new Vec2(8, 6)).All(c => world.CanBeGrove(c.X, c.Y))) bare = (p, p + new Vec2(8, 6));
            }
        if (bare is not { } grove) Fail("bare ground for a grove", "none");
        else
        {
            await BringFromUnderPanels((grove.A + grove.B) * 0.5);
            await ClickButton("tool:grove");
            await ClickWorld(grove.A);
            await Frames(3);
            await MoveTo(grove.B);
            await Frames(18);
            var ghost = _main.Tools.WallGhostCells;
            await ClickWorld(grove.B);
            await Step();
            await Frames(3);
            var marked = map.Deposits.Grove.Count;
            Check("a grove is marked with two clicks", ghost > 1 && marked == ghost, $"{ghost} shown, {marked} marked");
            await Shot("36r_grove");
            await ClickWorld(grove.A);
            await ClickWorld(grove.B);
            await Step();
            Check("and unmarked the same way", map.Deposits.Grove.Count == 0, $"{map.Deposits.Grove.Count}");
            await CancelTool();
        }
        await Campaign(day);
        world.ThreatsEnabled = threats;
    }

    /// <summary>Stage Ф6: a thief on the map, and soldiers sent with an ally against a town and then against the capital.</summary>
    private async Task Campaign(int day)
    {
        var (hud, sim) = (_main.Hud, _main.Sim);
        var world = sim.World;
        var d = world.Defs.Diplomacy;
        void Fill(string goods, int n)
        {
            if (world.StockTotal(goods) >= n) return;
            foreach (var (_, s) in world.Storages())
            {
                foreach (var r in new[] { "grain", "wood", "stone", "berries" }) if (r != goods) s.TakeUnreserved(r, 200);
                if (n > world.StockTotal(goods)) s.Add(goods, n - world.StockTotal(goods));
            }
        }
        var barracks = world.Buildings.FirstOrDefault(b => b.DefId == "barracks" && world.IsComplete(b.Id));
        if (barracks is null && FindFreeSpot(world, "barracks", _s) is { } spot)
        {
            Fill("wood", 60);
            Fill("stone", 60);
            sim.Enqueue(new PlaceBuildingCommand("barracks", spot, 0));
            await Step();
            barracks = world.Buildings.LastOrDefault(b => b.DefId == "barracks");
            await StepUntil(() =>
            {
                Fill("wood", 40);
                Fill("stone", 40);
                return barracks is not null && world.IsComplete(barracks.Id);
            }, day * 5);
        }
        if (barracks is null || !world.IsComplete(barracks.Id)) { Fail("a barracks for the campaign", Activities(world)); return; }
        Fill("weapons", 6);
        for (var i = 0; i < 4; i++) sim.Enqueue(new TrainSoldierCommand(barracks.Id, "infantry"));
        await Step();

        // A thief at night: the soldiers go for it without an order.
        world.ThreatsEnabled = true;
        var brigands = world.Diplomacy.Factions.First(f => DiplomacyRules.Def(world, f).Brigands);
        (brigands.TruceUntil, brigands.TheftDay) = (-1, Math.Max(1, world.Day));
        var came = await StepUntil(() => world.Enemies.Any(e => e.DefId == d.Deals.Thief), day * 2);
        await Frames(3);
        var thief = world.Enemies.FirstOrDefault(e => e.DefId == d.Deals.Thief);
        Check("a thief steals up by night and is drawn as a person", came && thief is not null && _main.WorldView.GetEnemyView(thief.Id)?.Person is not null);
        if (thief is not null)
        {
            await StepUntil(() => thief.Position.DistanceTo(_s) < 45 || world.GetEnemy(thief.Id) is null, day);
            await BringFromUnderPanels(thief.Position);
            await Frames(3);
            await Shot("36s_thief");
        }
        Check("the soldiers catch it by themselves", await StepUntil(() => world.EventLog.Any(e => e.Text.Contains("Злодія спіймано")), day) , string.Join(" | ", world.EventLog.TakeLast(4).Select(e => e.Text)));
        world.ThreatsEnabled = false;

        // An ally on bad terms with the enemy is asked along; one on good terms refuses.
        foreach (var x in world.Diplomacy.Factions) if (x.Stance == Stance.War) DiplomacyRules.MakePeace(world, x);
        var foe = world.Diplomacy.Get("chornogor")!;
        var (friend, other) = (world.Diplomacy.Get("brama")!, world.Diplomacy.Get("lypova")!);
        foreach (var a in new[] { friend, other }) (a.TradeAgreement, a.Alliance, a.Attitude, a.AtWarWith) = (true, true, 80, null);
        (foe.AtWarWith, friend.Relations[foe.Id], other.Relations[foe.Id]) = (null, -50, 30);
        Fill("bread", 90);
        if (!hud.Diplomacy.IsVisibleInTree()) await ClickButton("diplomacy");
        await Frames(5);
        await ClickButton($"dip:f:{foe.Id}");
        await ClickButton("dip:campaign");
        await Frames(18);
        Check("no campaign without a war", hud.Diplomacy.CampaignText.Contains("оголосіть війну") && hud.Buttons["dip:march"].Disabled, hud.Diplomacy.CampaignText);
        await ClickButton("dip:about");
        await ClickButton("dip:war");
        await Step();
        await ClickButton("dip:campaign");
        await Frames(18);
        List<Faction> allies = [.. world.Diplomacy.Factions.Where(a => a != foe && a.Alliance)];
        var (mine, theirs) = (allies.IndexOf(friend), allies.IndexOf(other));
        await ClickButton($"dip:ally{mine}");
        await ClickButton("dip:siege_more");
        await ClickButton("dip:siege_less");
        await Frames(18);
        Check("an ally is asked along, a friend of the enemy refuses", hud.Buttons[$"dip:ally{mine}"].ButtonPressed && hud.Buttons[$"dip:ally{theirs}"].Disabled
            && hud.Diplomacy.CampaignText.Contains("не свариться з ними") && hud.Diplomacy.CampaignText.Contains("проти захисту"), hud.Diplomacy.CampaignText);
        await Shot("36t_campaign");
        await ClickButton("dip:spare");
        await Frames(5);
        Check("a town may be spared", hud.Buttons["dip:spare"].ButtonPressed && hud.Diplomacy.CampaignText.Contains("добра слава"), hud.Diplomacy.CampaignText);
        await ClickButton("dip:taxes");
        await ClickButton("dip:march");
        await Step();
        var march = world.Diplomacy.Embassies.FirstOrDefault(e => e.Campaign);
        if (march is null) { Fail("the army sets out", $"{hud.StatusLabel.Text}: {hud.Diplomacy.CampaignText}"); return; }
        await StepUntil(() => march.Phase == EmbassyPhase.Going, day * 2);
        await Step(300);
        await Frames(18);
        Check("the army and the ally are on the road", world.AwayCount == march.People.Count && march.People.Count > 0 && march.Allies.Count == 1 && march.Aim == CampaignAim.Tribute && hud.Diplomacy.CampaignText.Contains("Ваш похід"), hud.Diplomacy.CampaignText);
        await Shot("36u_on_the_march");
        var town = foe.Towns.First(t => t.Name == march.Town);
        await StepUntil(() => { Fill("bread", 30); return !world.Diplomacy.Embassies.Contains(march); }, day * 12); // no feast in a famine
        await Frames(18);
        Check("the town is taken and pays tribute", world.Diplomacy.Battles is [{ Won: true, Tribute: true }] && town.TributeUntil > 0 && hud.Diplomacy.CampaignText.Contains("Останні битви"), hud.Diplomacy.CampaignText);
        await Shot("36v_report");
        Check("the settlement feasts the victory", world.EventLog.Any(e => e.Text.Contains("Поселення святкує")) && hud.SummaryLabel.Text.Contains("(свято)"), hud.SummaryLabel.Text);

        // What people tell: heard at once by whom it was done to, later by the rest.
        FameCheck();
        await ClickButton("dip:fame");
        await Frames(18);
        Check("the page of fame lists the tales", hud.Diplomacy.Text.Contains("Ваша слава тут") && hud.Diplomacy.ReasonsText.Contains("пограбували") && hud.Diplomacy.ReasonsText.Contains("прийняли біженців"),
            $"{hud.Diplomacy.Text}\n{hud.Diplomacy.ReasonsText}");
        await Shot("36va_fame");
        await ClickButton($"dip:f:{friend.Id}");
        await Frames(18);
        Check("a tale still on the road weighs nothing", hud.Diplomacy.ReasonsText.Contains("дійде сюди в день"), hud.Diplomacy.ReasonsText);
        await ClickButton($"dip:f:{foe.Id}");
        // A singer is fed, and the good deed is known; the monks take alms for the ill one.
        world.Diplomacy.Requests.Clear();
        world.Diplomacy.Offers.Clear();
        world.Diplomacy.Requests.Add(new DiplomaticRequest { Id = world.Diplomacy.NextId++, Faction = other.Id, Kind = RequestKind.Song, Until = world.Day + 3 });
        await Frames(18);
        Check("a singer asks for supper", hud.Diplomacy.AppealsText.Contains("кобзар"), hud.Diplomacy.AppealsText);
        await ClickButton("dip:yes0");
        await Step();
        await ClickButton("dip:f:monastyr");
        await ClickButton("dip:fame");
        await Frames(18);
        Check("fed, he sings", hud.Diplomacy.ReasonsText.Contains("співають пісню"), hud.Diplomacy.ReasonsText);
        await ClickButton("dip:embassy");
        await Frames(18);
        await ClickButton("dip:goal:atone");
        await Frames(18);
        Check("the monks would take alms for an ill deed", hud.Diplomacy.EmbassyText.Contains("Ченці заступляться"), hud.Diplomacy.EmbassyText);
        await Shot("36vb_alms");
        await ClickButton($"dip:f:{foe.Id}");
        void FameCheck()
        {
            var home = WorldMapRules.PlayerPlace(world.Defs);
            world.Diplomacy.Tales.Add(new Tale { Day = world.Day, Kind = TaleKind.Plundered, Faction = foe.Id, Town = town.Name, Place = town.Position, Value = d.Fame.Plundered });
            world.Diplomacy.Tales.Add(new Tale { Day = world.Day, Kind = TaleKind.RefugeesTaken, Faction = "monastyr", Place = home, Value = d.Fame.RefugeesTaken });
        }

        // The capital, held by very few: the faction is no more.
        (foe.Strength, foe.Capital.Population, town.WatchUntil) = (3, 10, world.Day + 10);
        Fill("bread", 90);
        foreach (var s in world.Settlers) s.Health = 1;
        await ClickButton("dip:about");
        await ClickButton("dip:campaign");
        await ClickButton($"dip:town{foe.Towns.IndexOf(town)}");
        await Frames(18);
        Check("a plundered town is known to keep watch", hud.Diplomacy.CampaignText.Contains("насторожі"), hud.Diplomacy.CampaignText);
        await ClickButton($"dip:town{foe.Towns.IndexOf(foe.Capital)}");
        await Frames(18);
        await Shot("36w_capital");
        // The window refreshes while the button is held down: the click must not be lost.
        var march2 = hud.Buttons["dip:march"];
        var at = GetViewport().GetFinalTransform() * march2.GetGlobalRect().GetCenter();
        await MoveScreen(at);
        Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left });
        await Frames(1);
        hud.Diplomacy.Refresh();
        await Frames(1);
        Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = false });
        await Frames(3);
        await Step();
        Check("a click is not lost when the window refreshes under it", world.Diplomacy.Embassies.Any(e => e.Campaign), hud.Diplomacy.CampaignText);
        await StepUntil(() => world.Diplomacy.Fallen.Count > 0, day * 8);
        await Frames(18);
        Check("with its capital the faction falls", world.Diplomacy.Get(foe.Id) is null && !hud.Buttons.ContainsKey($"dip:f:{foe.Id}") && hud.Diplomacy.Selected is not null, $"{world.Diplomacy.Fallen.Count}; {hud.Diplomacy.CampaignText}");
        await ClickButton("dip:campaign");
        await Frames(18);
        await Shot("36x_fallen");
        await StepUntil(() => world.Diplomacy.Embassies.Count == 0, day * 8);
        Check("the soldiers come home", world.AwayCount == 0);

        // The kinsmen of the fallen are seen on the road; they are not let onto the map here.
        (world.ThreatsEnabled, world.Diplomacy.Find(foe.Id)!.RevengeDay) = (true, world.Day);
        await StepUntil(() => world.Diplomacy.Journeys.Any(j => j.Faction == foe.Id), day * 2);
        await Frames(18);
        var avengers = world.Diplomacy.Journeys.FirstOrDefault(j => j.Faction == foe.Id);
        Check("avengers set out from the ruins", avengers is not null && Settlement.Presentation.Interface.FactionWords.March(world, avengers, world.Day).Contains("Месники"));
        await Shot("36y_avengers");
        world.Diplomacy.Journeys.RemoveAll(j => j.Faction == foe.Id);
        world.ThreatsEnabled = false;
        await ClickButton("diplomacy");
    }
}
