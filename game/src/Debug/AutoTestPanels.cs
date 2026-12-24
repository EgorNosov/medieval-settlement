using Godot;
using Settlement.Core.Defs;
using Settlement.Game.UI;
using Settlement.Simulation.Commands;

namespace Settlement.Game.Debug;

/// <summary>
/// Stage R12g: every panel and menu in the usual window sizes and at every interface scale — none
/// runs off the screen or lies on another one, and no word or button sticks out. Started with:
/// godot --path game -- --autotest --panels [--shots=DIR]
/// </summary>
public partial class AutoTest
{
    private static readonly Vector2I[] WindowSizes = [new(1280, 720), new(1600, 900), new(1920, 1080)];
    private static readonly string[] SidePanels = ["research", "trade", "military", "diplomacy", "log", "years", "stats", "combos", "creative", "help", "weather", "resource"];

    private async Task PanelTour()
    {
        await Frames(5);
        await ClickButton("menu:creative");
        await Frames(5);
        var (sim, hud) = (_main.Sim, _main.Hud);
        var world = sim.World;
        sim.Clock.Pause();
        // Something to tell of: people, homes and workplaces, technologies, a year of history.
        sim.Enqueue(new ChangePopulationCommand(20));
        var start = world.Map.StartPosition;
        foreach (var (def, i) in new[] { "house", "smithy", "tavern", "bakery", "barracks" }.Select((d, i) => (d, i)))
            for (var r = 12.0; r < 80; r += 3)
            {
                var p = start + new Settlement.Core.Geometry.Vec2(Math.Cos(i * 1.3), Math.Sin(i * 1.3)) * r;
                if (world.CheckBuildingPlacement(def, p, 0) != Settlement.Simulation.World.PlacementError.None) continue;
                sim.Enqueue(new PlaceBuildingCommand(def, p, 0));
                sim.StepOnce();
                break;
            }
        sim.Enqueue(new FinishAllConstructionCommand());
        for (var i = 0; i < 1500; i++) sim.StepOnce();
        // The diplomacy window at its fullest: four appeals, a long memory, people on the roads.
        var (dip, half) = (world.Diplomacy, world.Defs.Diplomacy.World);
        foreach (var f in dip.Factions)
        {
            var other = dip.Factions.First(x => x != f);
            dip.Requests.Add(new() { Id = dip.NextId++, Faction = f.Id, Kind = Settlement.Simulation.Diplomacy.RequestKind.Support, Against = other.Id, Until = world.Day + 50 });
            Settlement.Simulation.World.FactionLore.Remember(world, f, Settlement.Simulation.Diplomacy.DeedKind.SupportedEnemy, -5, other.Id);
            dip.Journeys.Add(new()
            {
                Faction = f.Id, Kind = Settlement.Simulation.Diplomacy.PartyKind.Army, Count = 6, From = f.Capital.Position, To = new(half.Width / 2, half.Height / 2),
                ToPlayer = true, StartDay = world.Day - 1, ArrivesDay = world.Day + 2,
            });
        }
        // One embassy on the road and one held; the page of embassies is looked over as well.
        foreach (var (f, phase) in dip.Factions.Take(2).Zip([Settlement.Simulation.Diplomacy.EmbassyPhase.Going, Settlement.Simulation.Diplomacy.EmbassyPhase.Held]))
            dip.Embassies.Add(new()
            {
                Id = dip.NextEmbassyId++, Faction = f.Id, People = world.Settlers.Take(3).Select(s => s.Id.Value).ToList(), Phase = phase,
                Start = world.Day - 1, End = world.Day + 3, RoadDays = 4, Place = f.Capital.Position,
            });
        // A war with allies at hand and reports of battles: the page of campaigns at its fullest.
        foreach (var a in dip.Factions.Where(a => a.Id is "lypova" or "brama" or "lisovyky")) (a.TradeAgreement, a.Alliance) = (true, true);
        var enemy = dip.Factions.First(f => f.Id == "chornogor");
        enemy.Stance = Settlement.Simulation.Diplomacy.Stance.War;
        foreach (var won in new[] { true, false, true })
            dip.Battles.Add(new()
            {
                Day = 12, Faction = enemy.Id, Town = enemy.Towns[1].Name, Won = won, Tribute = won, Ours = 42, Allied = 10, Theirs = 31, Sent = 8,
                Dead = [.. world.Settlers.Take(3).Select(s => s.Name)], Wounded = [.. world.Settlers.Skip(3).Take(4).Select(s => s.Name)],
                Allies = [new() { Faction = "brama", Men = 3, Lost = 1 }], Loot = new() { ["coins"] = 60, ["tools"] = 8, ["weapons"] = 4 },
            });
        dip.Requests[3] = new() { Id = dip.Requests[3].Id, Faction = "orda", Kind = Settlement.Simulation.Diplomacy.RequestKind.Tribute, Resource = "grain", Amount = 40, Until = world.Day + 50 };
        (dip.Factions[0].Loan, dip.Factions[1].Protects) = (new() { Owed = 144, Due = world.Day - 2 }, true);
        await Frames(5);
        var smithy = world.Buildings.First(b => b.DefId == "smithy").Id;
        var store = world.Storages().First().Building.Id;
        var window = GetWindow();
        // --size=1280x720: only that window (three runs side by side take a third of the time).
        var only = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--size="))?["--size=".Length..];
        _main.WorldView.Visible = false; // only the panels are looked at: the map would cost most of the time
        foreach (var size in WindowSizes.Where(s => only is null || only == $"{s.X}x{s.Y}"))
            foreach (var scale in GameSettings.UiScaleChoices)
            {
                window.Size = size;
                _main.Settings.UiScale = scale;
                _main.ApplyUiScale();
                await Frames(6);
                var real = GetTree().Root.ContentScaleFactor;
                var at = $"{size.X}x{size.Y} at {scale * 100:0}%" + (real < scale - 0.005f ? $" (kept to {real * 100:0}%)" : "");
                Check($"the window is {at}", window.Size == size && Math.Abs(GetViewport().GetVisibleRect().Size.X - size.X / real) < 2, $"{window.Size}, {GetViewport().GetVisibleRect().Size}");
                var wrong = new List<string>();
                var shown = 0;
                foreach (var key in SidePanels)
                    foreach (var selected in new[] { false, true })
                    {
                        _main.Tools.ClearSelected();
                        if (selected) _main.Tools.ShowBuilding(smithy);
                        hud.OpenSide(key);
                        await Frames(18); // the panels are refreshed five times a second
                        if (hud.OpenPanels.Any(p => p.Name == hud.SideName(key))) shown++;
                        else if (!selected) wrong.Add($"{key} does not open");
                        LookOver($"{key}{(selected ? "+selection" : "")}", wrong);
                        if (!selected || key is not ("creative" or "diplomacy")) continue;
                        _main.WorldView.Visible = true;
                        await Shot($"{size.X}_{scale * 100:0}_{key}", look: false);
                        _main.WorldView.Visible = false;
                    }
                hud.OpenSide("diplomacy");
                foreach (var f in dip.Factions.Take(3))
                {
                    // On the road, held (with the form for a second embassy) and nobody sent: the page in all its shapes.
                    hud.Diplomacy.Select(f.Id);
                    await Frames(3);
                    await ClickButton("dip:embassy");
                    await Frames(18);
                    if (!hud.Diplomacy.EmbassyText.Contains(f == dip.Factions[2] ? "Оберіть" : "Ваше посольство")) wrong.Add($"embassy of {f.Id}: {hud.Diplomacy.EmbassyText}");
                    LookOver($"embassy:{f.Id}", wrong);
                    _main.WorldView.Visible = true;
                    await Shot($"{size.X}_{scale * 100:0}_embassy_{f.Id}", look: false);
                    _main.WorldView.Visible = false;
                }
                // The longest form: a deal.
                hud.Diplomacy.Select(dip.Factions[3].Id);
                await ClickButton("dip:embassy");
                await ClickButton("dip:goal:order");
                await Frames(18);
                LookOver("embassy:order", wrong);
                await ClickButton("dip:goal:marriage");
                await Frames(18);
                LookOver("embassy:marriage", wrong);
                foreach (var f in dip.Factions.Skip(2))
                {
                    hud.Diplomacy.Select(f.Id);
                    await ClickButton("dip:about");
                    await Frames(18);
                    LookOver($"about:{f.Id}", wrong);
                }
                foreach (var f in new[] { enemy, dip.Factions[0] })
                {
                    hud.Diplomacy.Select(f.Id);
                    await ClickButton("dip:campaign");
                    await Frames(18);
                    LookOver($"campaign:{f.Id}", wrong);
                    if (f != enemy) continue;
                    _main.WorldView.Visible = true;
                    await Shot($"{size.X}_{scale * 100:0}_campaign", look: false);
                    _main.WorldView.Visible = false;
                }
                hud.Diplomacy.Select(dip.Factions[1].Id);
                await ClickButton("dip:about");
                await Frames(18);
                LookOver("about:protector", wrong);
                hud.Diplomacy.Select(dip.Factions[0].Id);
                await Frames(18);
                LookOver("about:debtor", wrong);
                hud.OpenSide(null);
                hud.Pinned.Pin(store, null);
                foreach (var category in world.Defs.Categories.Where(c => world.Defs.Buildings.Any(b => b.Category == c.Id)))
                {
                    await ClickButton("cat:" + category.Id);
                    await Frames(3);
                    LookOver("cat:" + category.Id + "+pinned", wrong);
                }
                foreach (var tool in new[] { "tool:grove", "tool:road", "tool:select" })
                {
                    await ClickButton(tool); // the widest hints of the bar below
                    await Frames(3);
                    LookOver(tool, wrong);
                }
                hud.Pinned.Pin(null, null);
                _main.Tools.ClearSelected();
                foreach (var screen in new[] { GameMenus.Screen.Game, GameMenus.Screen.Save, GameMenus.Screen.Load, GameMenus.Screen.Settings, GameMenus.Screen.Main })
                {
                    _main.Menus.Show(screen);
                    foreach (var tab in screen == GameMenus.Screen.Settings ? new[] { "game", "graphics", "interface", "controls" } : [""])
                    {
                        if (tab.Length > 0) await ClickButton("tab:" + tab);
                        await Frames(3);
                        LookOver($"menu {screen} {tab}", wrong, _main.Menus);
                    }
                }
                _main.Menus.Show(GameMenus.Screen.None);
                await Frames(2);
                Check($"panels and menus fit {at}", wrong.Count == 0, $"{shown} side panels shown; " + string.Join("; ", wrong.Distinct().Take(12)));
            }
    }

    /// <summary>Whatever sticks out of the screen (or of the part that scrolls), and panels lying on each other.</summary>
    private void LookOver(string where, List<string> wrong, Node? root = null)
    {
        var screen = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size).Grow(0.5f);
        foreach (var c in (root ?? _main.Hud).FindChildren("*", "Control", true, false).OfType<Control>())
        {
            if (!c.IsVisibleInTree() || c is not (Label or BaseButton or PanelContainer)) continue;
            var rect = c.GetGlobalRect();
            Control? scroll = null;
            for (var p = c.GetParent(); p is not null && scroll is null; p = p.GetParent()) scroll = p as ScrollContainer;
            // What scrolls may be out of sight above and below, never at the sides.
            var room = scroll?.GetGlobalRect().Grow(0.5f) ?? screen;
            var fits = scroll is null ? room.Encloses(rect) : rect.Position.X >= room.Position.X && rect.End.X <= room.End.X;
            if (!fits) wrong.Add($"{where}: {c.GetType().Name} '{(c is Label l ? l.Text : c is Button b ? b.Text : c.Name)}' {rect} out of {room}");
        }
        if (root is not null) return;
        var panels = _main.Hud.OpenPanels.Select(p => (p.Name, Rect: p.GetGlobalRect())).ToList();
        for (var i = 0; i < panels.Count; i++)
            for (var j = i + 1; j < panels.Count; j++)
                if (panels[i].Rect.Grow(-0.5f).Intersects(panels[j].Rect)) wrong.Add($"{where}: {panels[i]} on {panels[j]}");
    }
}
