using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Simulation.Commands;

namespace Settlement.Game.Debug;

/// <summary>
/// Pictures for the site: --film --scenes=site,... --stills=FOLDER. One village from one place through
/// the year and by night, so that the page can change the season under the reader's eyes.
/// </summary>
public partial class Film
{
    private async Task Site()
    {
        await Village("winter", 200);
        // The fields are sown in spring, stand tall in summer and are ripe in autumn.
        foreach (var (id, ticks) in new[] { ("spring", 2500), ("summer", 9000), ("autumn", 2500), ("winter", 3000) })
        {
            Season(id);
            await Live(ticks);
            await SiteShot(id);
        }
        await Hour(19.5);
        LightHomes(1);
        await SiteShot("evening");
        LightHomes(0);
    }

    private async Task SiteShot(string name)
    {
        // The village to the right of the middle: the name of the game stands on the left.
        Look(_heart + new Vec2(-13, 15), 2.5f);
        await Frames(30);
        await Still(name);
    }

    /// <summary>The same village from the afternoon to the morning, really lived through: behind the main menu.</summary>
    private async Task Menu(string season, int ticks)
    {
        await Village("summer", 200);
        Season(season);
        await Live(ticks);
        await Hour(16);
        var perHour = World.Defs.Calendar.SecondsPerDay * _main.Sim.Clock.TicksPerSecond / 24.0;
        for (var hour = 16; hour < 33; hour++)
        {
            LightHomes(hour is >= 18 and < 31 ? hour < 23 ? 1.0 : 0.35 : 0);
            await SiteShot($"{season}_{hour % 24:00}");
            for (var i = 0; i < perHour; i++) _main.Sim.StepOnce();
        }
        // Where the smoke of the menu rises: parts of the picture's width and height.
        var size = GetViewport().GetVisibleRect().Size;
        foreach (var home in World.Buildings.Where(b => b.DefId is "house" or "tavern"))
            foreach (var top in _main.WorldView.GetBuildingView(home.Id)?.ChimneyTops ?? [])
            {
                var at = GetViewport().GetCanvasTransform() * Units.ToScreen(top.Ground, top.Z);
                GD.Print(System.FormattableString.Invariant($"FILM smoke [{at.X / size.X:0.0000}, {at.Y / size.Y:0.0000}] {home.DefId}"));
            }
    }

    /// <summary>So large a part of the homes has light in the windows, whoever is out just now.</summary>
    private void LightHomes(double part)
    {
        var lit = _main.WorldView.ForcedLit;
        lit.Clear();
        var homes = World.Buildings.Where(b => b.DefId is "house" or "tavern" or "healer" or "barracks").ToList();
        for (var i = 0; i < homes.Count; i++)
            if (i * 0.618 % 1 < part) lit.Add(homes[i].Id);
    }

    /// <summary>Goes on to an hour of the next day; the clock then runs by itself.</summary>
    private async Task Hour(double hour)
    {
        var sim = _main.Sim;
        var cal = World.Defs.Calendar;
        var perDay = (long)(cal.SecondsPerDay * sim.Clock.TicksPerSecond);
        var from = ((hour / 24 - cal.DayStart) % 1 + 1) % 1;
        sim.Clock.RestoreTick((World.Day + 1) * perDay + (long)(from * perDay));
        for (var i = 0; i < 20; i++) sim.StepOnce();
        sim.Enqueue(new SetTimeOfDayCommand(null));
        sim.StepOnce();
        await Frames(5);
    }

    /// <summary>The picture as it stands, without titles; nothing when a film is being made.</summary>
    private async Task Still(string name)
    {
        if (_stills is null) return;
        (_plate.Visible, _big.Visible, _black.Visible) = (false, false, false);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(_stills, name + ".png"));
        _black.Visible = true;
    }
}
