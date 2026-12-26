using System.Text.Json;
using System.Security.Cryptography;
using Settlement.Core.Defs;
using Settlement.Core.Time;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Construction;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Resources;
using Settlement.Simulation.Roads;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;
using Settlement.Simulation.World.Generation;

namespace Settlement.Simulation.Persistence;

/// <summary>
/// Converts the running simulation to <see cref="SaveModel"/> and back. Terrain heights and soil are
/// made again from the seed (they never change); everything that changes during play is copied.
/// A restored game continues exactly as the original would have (see PersistenceTests).
/// </summary>
public static class Snapshot
{
    public static SaveModel Capture(GameSimulation sim)
    {
        var w = sim.World;
        var ids = w.NextIds;
        var d = new WorldData
        {
            Day = w.Day,
            LastArrivalDay = w.LastArrivalDay,
            LastFamilyDay = w.LastFamilyDay,
            LastSkillDay = w.LastSkillDay,
            ForestWarned = w.ForestWarned,
            LastForestDay = w.LastForestDay,
            Clans = [.. w.Clans.Values.Select(x => x.Copy())],
            Masters = [.. w.Masters],
            Ancestors = [.. w.Ancestors.Values],
            LastAgeDay = w.LastAgeDay,
            HasCouncil = w.HasCouncil,
            Wedding = w.Wedding is { } wed ? wed with { Couples = [.. wed.Couples] } : null,
            LastWeddingFeast = w.LastWeddingFeast,
            Famine = w.Famine,
            EatSeed = w.EatSeed,
            ThreatsEnabled = w.ThreatsEnabled,
            Creative = new CreativeData
            {
                Enabled = w.Creative.Enabled,
                InfiniteResources = w.Creative.InfiniteResources,
                Season = w.Creative.Season,
                Weather = w.Creative.Weather,
                Snow = w.Creative.Snow,
                TimeOfDay = w.Creative.TimeOfDay,
                Intensity = w.Creative.Intensity,
                Wind = w.Creative.Wind,
                WindAngle = w.Creative.WindAngle,
            },
            NextBuildingId = ids.Building,
            NextRoadId = ids.Road,
            NextSettlerId = ids.Settler,
            NextCaravanId = w.NextCaravanId,
            NextEnemyId = w.NextEnemyId,
            NextRaidId = w.NextRaidId,
            NextSquadId = w.NextSquadId,
            Terrain = Convert.ToBase64String(w.Map.TerrainCells),
            DepositResources = Convert.ToBase64String(w.Map.Deposits.RawResources),
            DepositAmounts = Convert.ToBase64String(ToBytes(w.Map.Deposits.RawAmounts)),
            ReservedDeposits = w.Map.Deposits.ReservedCells.ToList(),
            Saplings = new(w.Map.Deposits.RawSaplings),
            Grove = [.. w.Map.Deposits.Grove],
            Buildings = w.Buildings.Select(b => CaptureBuilding(b, w.GetState(b.Id)!)).ToList(),
            Roads = w.Roads.Select(r => new RoadData { Id = r.Id.Value, Def = r.DefId, Start = r.Start, End = r.End }).ToList(),
            Ruins = w.Ruins.Select(r => new RuinData
            {
                Id = r.Id.Value, Def = r.DefId, Level = r.Level, Position = r.Position, Rotation = r.Rotation,
                Day = r.Day, Cause = r.Cause, Clearing = CaptureSite(r.Clearing),
            }).ToList(),
            Settlers = w.Settlers.Select(CaptureSettler).ToList(),
            Away = w.Away.Select(CaptureSettler).ToList(),
            Bodies = w.Bodies.Select(b => new BodyData
            {
                Id = b.Id.Value, Name = b.Name, Race = b.RaceId, Appearance = b.Appearance, Age = b.Age, Position = b.Position, DiedAt = b.DiedAt, Cause = b.Cause,
                Bearer = b.Bearer?.Value, Carried = b.Carried,
            }).ToList(),
            Climate = new ClimateData
            {
                Season = w.Climate.Season, Weather = w.Climate.Weather, WeatherDay = w.Climate.WeatherDay,
                CoverDay = w.Climate.CoverDay, SnowBefore = w.Climate.SnowBefore, Snow = w.Climate.Snow,
                IceBefore = w.Climate.IceBefore, Ice = w.Climate.Ice,
                From = SpellData(w.Climate.From), To = SpellData(w.Climate.To),
                ChangeStart = w.Climate.ChangeStart, ChangeTicks = w.Climate.ChangeTicks,
                Next = w.Climate.Next is { } next ? SpellData(next) : null, NextStart = w.Climate.NextStart,
                Wet = w.Climate.Wet, SnowStage = w.Climate.SnowStage, IceState = w.Climate.IceState,
            },
            Research = new ResearchData
            {
                Current = w.Research.Current,
                Progress = new(w.Research.Progress, StringComparer.Ordinal),
                Done = w.Research.Done.ToList(),
            },
            Stats = new StatsData
            {
                ProducedToday = Sorted(w.Stats.ProducedToday),
                ConsumedToday = Sorted(w.Stats.ConsumedToday),
                ProducedTotal = Sorted(w.Stats.ProducedTotals),
                ConsumedTotal = Sorted(w.Stats.ConsumedTotals),
                SpoiledToday = Sorted(w.Stats.SpoiledToday),
                SpoiledTotal = Sorted(w.Stats.SpoiledTotals),
                ArrivalsToday = w.Stats.ArrivalsToday,
                DeathsToday = w.Stats.DeathsToday,
                TotalArrivals = w.Stats.TotalArrivals,
                TotalDeaths = w.Stats.TotalDeaths,
                TotalBirths = w.Stats.TotalBirths,
                History = w.Stats.History.Select(DayData.From).ToList(),
            },
            Market = new MarketData
            {
                SellFactor = new(w.Market.SellFactor, StringComparer.Ordinal),
                BuyFactor = new(w.Market.BuyFactor, StringComparer.Ordinal),
                CoinBalance = w.Market.CoinBalance,
                LastRecoveryDay = w.Market.LastRecoveryDay,
            },
            TradeOrders = new(w.TradeOrders, StringComparer.Ordinal),
            Caravans = w.Caravans.Select(c => new CaravanData
            {
                Id = c.Id, Position = c.Position, PreviousPosition = c.PreviousPosition, Exit = c.Exit, Post = c.Post.Value,
                Phase = c.Phase, Path = c.Path?.ToList(), PathIndex = c.PathIndex, Timer = c.Timer,
                Goods = new(c.Goods, StringComparer.Ordinal), Faction = c.Faction,
            }).ToList(),
            LastCaravanDay = w.LastCaravanDay,
            LastTrade = w.LastTrade,
            Enemies = w.Enemies.Select(e => new EnemyData
            {
                Id = e.Id, Def = e.DefId, Raid = e.Raid, Position = e.Position, PreviousPosition = e.PreviousPosition, Hp = e.Hp,
                Cooldown = e.Cooldown, Path = e.Path?.ToList(), PathIndex = e.PathIndex, PathGoal = e.PathGoal,
                RepathTimer = e.RepathTimer, Leaving = e.Leaving, Stealing = e.Stealing, LootResource = e.LootResource,
                LootAmount = e.LootAmount, TargetSettler = e.TargetSettler?.Value, TargetBuilding = e.TargetBuilding?.Value,
            }).ToList(),
            Raids = w.Raids.Select(r => new RaidData
            {
                Id = r.Id, EventId = r.EventId, Enemy = r.Enemy, Exit = r.Exit, StartSeconds = r.StartSeconds,
                Members = r.Members.ToList(), Phase = r.Phase, Killed = r.Killed, InitialCount = r.InitialCount,
                Stolen = new(r.Stolen, StringComparer.Ordinal), Faction = r.Faction,
            }).ToList(),
            Squads = w.Squads.Values.Select(q => new SquadData
            {
                Id = q.Id, Name = q.Name, Home = q.Home.Value, Members = q.Members.Select(m => m.Value).ToList(), Order = q.Order, Levy = q.Levy,
            }).ToList(),
            EventLog = w.EventLog.ToList(),
            EventLastDay = new(w.EventLastDay, StringComparer.Ordinal),
            LastThreatDay = w.LastThreatDay,
            ForcedEvents = w.ForcedEvents.ToList(),
            LastEventRollDay = w.LastEventRollDay,
            Diplomacy = CopyDiplomacy(w.Diplomacy),
            PlayerRace = w.PlayerRace,
            Difficulty = w.Difficulty.Id,
        };
        return new SaveModel { Seed = w.Seed, Tick = sim.Clock.CurrentTick, MapFingerprint = MapFingerprint(w.Map), World = d };
    }

    /// <summary>Builds a simulation from a save. Throws <see cref="SaveException"/> if the save does not fit the data.</summary>
    public static GameSimulation Restore(DefDatabase defs, SaveModel save, GameClock? clock = null)
    {
        var map = MapGenerator.Generate(defs, save.Seed);
        if (MapFingerprint(map) != save.MapFingerprint)
            throw new SaveException(SaveError.DataMismatch, "The map made from this seed differs from the saved one: game data changed.");

        var d = save.World;
        try
        {
            RestoreMap(map, d);
            var w = new GameWorld(defs, map, save.Seed);
            RestoreWorld(w, d, save.Tick);
            var sim = new GameSimulation(w, clock);
            sim.Clock.RestoreTick(save.Tick);
            return sim;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException or InvalidDataException or FormatException
                                       or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new SaveException(SaveError.DataMismatch, "The save does not fit the current game data: " + ex.Message, ex);
        }
    }

    // ----- Capture helpers -----

    private static BuildingData CaptureBuilding(Building b, BuildingState s) => new()
    {
        Id = b.Id.Value,
        Def = b.DefId,
        Position = b.Position,
        Rotation = b.Rotation,
        Site = CaptureSite(s.Site),
        Upgrade = CaptureSite(s.Upgrade),
        Repair = CaptureSite(s.Repair),
        Level = s.Level,
        Field = s.Field is { } f ? new FieldData
        {
            Crop = f.Crop, Growing = f.Growing, Stage = f.Stage, Growth = f.Growth, Health = f.Health, Remaining = f.Remaining,
            Claimed = f.Claimed, Fertility = f.Fertility, AreaM2 = f.AreaM2, Soil = f.Soil, LastCrop = f.LastCrop, Sown = f.Sown, Resting = f.Resting,
        } : null,
        Storage = CaptureStock(s.Storage),
        Input = CaptureStock(s.Input),
        Output = CaptureStock(s.Output),
        Workers = s.Workers.Select(x => x.Value).ToList(),
        Residents = s.Residents.Select(x => x.Value).ToList(),
        Garrison = s.Garrison.Select(x => x.Value).ToList(),
        Graves = s.Graves.Count > 0 ? s.Graves.ToList() : null,
        Status = s.Status,
        Unreachable = s.Unreachable,
        Hp = s.Hp,
        Fire = s.Fire,
        HearthUntil = s.HearthUntil,
        Wear = s.Wear,
        Scorch = s.Scorch,
        DefenseCooldown = s.DefenseCooldown,
        Priority = s.Priority,
        WorkerLimit = s.WorkerLimit,
        Paused = s.Paused,
        StockLimit = s.StockLimit,
        AutoLimit = s.AutoLimit,
        Replant = s.Replant,
        RepairPriority = s.RepairPriority,
    };

    private static SiteData? CaptureSite(ConstructionSite? site) => site is null ? null : new SiteData
    {
        Required = Sorted(site.Required),
        Delivered = Sorted(site.Delivered),
        Incoming = Sorted(site.Incoming),
        WorkRequired = site.WorkRequired,
        WorkDone = site.WorkDone,
    };

    private static StockData? CaptureStock(Stockpile? stock) => stock is null ? null : new StockData
    {
        Capacity = stock.Capacity,
        Amounts = Sorted(stock.Contents),
        ReservedOut = Sorted(stock.ReservedOut.Where(kv => kv.Value != 0)),
        ReservedIn = stock.ReservedIn,
        Spoiling = new(stock.Spoiling.Where(kv => kv.Value > 0).ToDictionary(), StringComparer.Ordinal),
    };

    private static SettlerData CaptureSettler(Settler s) => new()
    {
        Id = s.Id.Value,
        Name = s.Name,
        Race = s.RaceId,
        Appearance = s.Appearance,
        Position = s.Position,
        PreviousPosition = s.PreviousPosition,
        Home = s.Home?.Value,
        Workplace = s.Workplace?.Value,
        CargoResource = s.CargoResource,
        CargoAmount = s.CargoAmount,
        Plan = s.Plan.ToList(),
        StepIndex = s.StepIndex,
        Path = s.Path?.ToList(),
        PathIndex = s.PathIndex,
        Timer = s.Timer,
        StepStarted = s.StepStarted,
        Activity = s.Activity,
        Reservations = s.Reservations.ToList(),
        Needs = s.Needs.ToArray(),
        Health = s.Health,
        Mood = s.Mood,
        Efficiency = s.Efficiency,
        ToolLife = s.ToolLife,
        Soldier = s.Soldier is { } q ? new SoldierData
        {
            Unit = q.Unit, Squad = q.Squad, OnDuty = q.OnDuty, GarrisonedIn = q.GarrisonedIn?.Value, Cooldown = q.Cooldown,
            Target = q.Target, RepathTimer = q.RepathTimer, PathGoal = q.PathGoal,
        } : null,
        Disease = s.Disease,
        DiseaseLeft = s.DiseaseLeft,
        ImmuneUntilDay = s.ImmuneUntilDay,
        Hiding = s.Hiding,
        HarmCause = s.HarmCause,
        Embassy = s.Embassy,
        Journeys = s.Journeys,
        Herbalist = s.Herbalist,
        Craft = s.Craft,
        Spouse = s.Spouse,
        Wound = s.Wound is { } wound ? new Wound { DaysLeft = wound.DaysLeft, Treated = wound.Treated, Festering = wound.Festering, Worst = wound.Worst, Cause = wound.Cause } : null,
        Lame = s.Lame,
        Scar = s.Scar,
        Grief = s.Grief,
        GriefFor = s.GriefFor,
        Carrier = s.Carrier?.Value,
        MemorialDay = s.MemorialDay,
        Sex = s.Sex,
        Born = s.Born,
        Mother = s.Mother,
        Father = s.Father,
        Betrothed = s.Betrothed,
        WeddingDay = s.WeddingDay,
        DueAt = s.DueAt,
        ExpectsFrom = s.ExpectsFrom,
        LastBirthAt = s.LastBirthAt,
        LyingInUntil = s.LyingInUntil,
        Nursed = s.Nursed,
        Namesake = s.Namesake,
        CelebratedDay = s.CelebratedDay,
        Guardian = s.Guardian,
        NextChoreAt = s.NextChoreAt,
        Skills = s.Skills.Count > 0 ? new(s.Skills, StringComparer.Ordinal) : null,
        Deeds = s.Deeds.Count > 0 ? new(s.Deeds, StringComparer.Ordinal) : null,
        SecretWork = s.SecretWork,
        Teacher = s.Teacher,
        NextLessonAt = s.NextLessonAt,
        Clan = s.Clan,
        FadesUntil = s.FadesUntil,
        Farewells = s.Farewells.Count > 0 ? [.. s.Farewells] : null,
        Heirloom = s.Heirloom,
        Nickname = s.Nickname,
        Temper = s.Temper,
    };

    // ----- Restore helpers -----

    private static void RestoreMap(TerrainMap map, WorldData d)
    {
        var terrain = Convert.FromBase64String(d.Terrain);
        if (terrain.Length != map.TerrainCells.Length) throw new InvalidDataException("Terrain size does not match the map.");
        terrain.CopyTo(map.TerrainCells, 0);
        map.Deposits.Restore(Convert.FromBase64String(d.DepositResources), ToUShorts(Convert.FromBase64String(d.DepositAmounts)), d.ReservedDeposits, d.Saplings, d.Grove);
    }

    private static WeatherSpellData SpellData(WeatherSpell x) =>
        new() { Weather = x.Weather, Intensity = x.Intensity, WindAngle = x.WindAngle, Wind = x.Wind };

    private static WeatherSpell Spell(GameWorld w, WeatherSpellData x)
    {
        if (x.Weather < 0 || x.Weather >= w.Defs.Weather.Count || x.Intensity is < 0 or > 1 || x.Wind is < 0 or > 1 || !double.IsFinite(x.WindAngle))
            throw new InvalidDataException("Weather spell out of range.");
        return new WeatherSpell(x.Weather, x.Intensity, x.WindAngle, x.Wind);
    }

    private static void RestoreWorld(GameWorld w, WorldData d, long tick)
    {
        w.Day = d.Day;
        w.LastArrivalDay = d.LastArrivalDay;
        (w.LastFamilyDay, w.LastWeddingFeast) = (d.LastFamilyDay, d.LastWeddingFeast);
        (w.LastSkillDay, w.ForestWarned, w.LastForestDay) = (d.LastSkillDay, d.ForestWarned, d.LastForestDay);
        foreach (var clan in d.Clans ?? [])
            if (clan.Deed is { } deed ? w.Defs.Deed(deed) is not null : w.Defs.Skill(clan.Skill) is not null) w.Clans[clan.Id] = clan.Copy();
        w.Masters.AddRange((d.Masters ?? []).Where(m => w.Defs.Skill(m.Skill) is not null));
        foreach (var dead in d.Ancestors ?? []) w.Ancestors[dead.Id] = dead;
        w.LastAgeDay = d.LastAgeDay;
        w.HasCouncil = d.HasCouncil;
        w.Wedding = d.Wedding is { } wed ? wed with { Couples = [.. wed.Couples] } : null;
        w.Famine = d.Famine;
        w.EatSeed = d.EatSeed;
        w.ThreatsEnabled = d.ThreatsEnabled;
        w.Creative.Enabled = d.Creative.Enabled;
        w.Creative.InfiniteResources = d.Creative.InfiniteResources;
        w.Creative.Season = d.Creative.Season;
        w.Creative.Weather = d.Creative.Weather;
        if (d.Creative.Snow is { } snow && (snow < 0 || snow > 1)) throw new InvalidDataException("Creative snow cover out of range.");
        w.Creative.Snow = d.Creative.Snow;
        if (d.Creative.TimeOfDay is { } phase && !Enum.IsDefined(phase)) throw new InvalidDataException("Creative time of day unknown.");
        w.Creative.TimeOfDay = d.Creative.TimeOfDay;
        if (d.Creative.Intensity is <= 0 or > 1 || d.Creative.Wind is < 0 or > 1 || d.Creative.WindAngle is { } wa && !double.IsFinite(wa))
            throw new InvalidDataException("Creative weather out of range.");
        w.Creative.Intensity = d.Creative.Intensity;
        w.Creative.Wind = d.Creative.Wind;
        w.Creative.WindAngle = d.Creative.WindAngle;
        w.NextIds = (d.NextBuildingId, d.NextRoadId, d.NextSettlerId);
        w.NextCaravanId = d.NextCaravanId;
        w.NextEnemyId = d.NextEnemyId;
        w.NextRaidId = d.NextRaidId;
        w.NextSquadId = d.NextSquadId;

        foreach (var b in d.Buildings)
        {
            _ = w.Defs.Building(b.Def); // unknown building → KeyNotFoundException → DataMismatch
            var state = new BuildingState
            {
                Site = RestoreSite(b.Site),
                Upgrade = RestoreSite(b.Upgrade),
                Repair = RestoreSite(b.Repair),
                Level = b.Level,
                Field = b.Field is { } f ? new FieldState
                {
                    Crop = f.Crop, Growing = f.Growing, Stage = f.Stage, Growth = f.Growth, Health = f.Health, Remaining = f.Remaining,
                    Claimed = f.Claimed, Fertility = f.Fertility, AreaM2 = f.AreaM2,
                    Soil = f.Soil is >= 0 and <= 1 ? f.Soil : throw new InvalidDataException("Soil out of range."),
                    Sown = f.Sown is >= 0 and <= 1 ? f.Sown : throw new InvalidDataException("Seed out of range."),
                    LastCrop = f.LastCrop is null ? null : w.Defs.Crop(f.LastCrop).Id, Resting = f.Resting,
                } : null,
                Storage = RestoreStock(b.Storage, w.Defs.Building(b.Def).FoodOnly),
                Input = RestoreStock(b.Input),
                Output = RestoreStock(b.Output),
                Status = b.Status,
                Unreachable = b.Unreachable,
                Hp = b.Hp,
                Fire = b.Fire,
                HearthUntil = b.HearthUntil < 0 ? throw new InvalidDataException("Hearth time out of range.") : b.HearthUntil,
                Wear = b.Wear is >= 0 and <= 1 ? b.Wear : throw new InvalidDataException("Wear out of range."),
                Scorch = b.Scorch is >= 0 and <= 1 ? b.Scorch : throw new InvalidDataException("Soot out of range."),
                DefenseCooldown = b.DefenseCooldown,
                Priority = b.Priority,
                WorkerLimit = b.WorkerLimit,
                Paused = b.Paused,
                StockLimit = b.StockLimit,
                AutoLimit = b.AutoLimit,
                Replant = b.Replant,
                RepairPriority = Enum.IsDefined(b.RepairPriority) ? b.RepairPriority : throw new InvalidDataException("Repair priority out of range."),
            };
            // Saved when storehouses were smaller: as big as the rules say now. Never smaller than saved (creative mode).
            if (state.Storage is { } storage)
                storage.Resize(Math.Max(storage.Capacity, GameWorld.StorageCapacityOf(w.Defs.Building(b.Def), b.Level)));
            if ((state.Site is null ? 0 : 1) + (state.Upgrade is null ? 0 : 1) + (state.Repair is null ? 0 : 1) > 1)
                throw new InvalidDataException("A building has more than one site.");
            state.Workers.AddRange(b.Workers.Select(x => new SettlerId(x)));
            state.Residents.AddRange(b.Residents.Select(x => new SettlerId(x)));
            state.Garrison.AddRange(b.Garrison.Select(x => new SettlerId(x)));
            state.Graves.AddRange(b.Graves ?? []);
            w.RestoreBuilding(b.Def, new BuildingId(b.Id), b.Position, b.Rotation, state);
        }
        foreach (var r in d.Roads) w.RestoreRoad(r.Def, new RoadId(r.Id), r.Start, r.End);
        foreach (var r in d.Ruins ?? [])
        {
            var def = w.Defs.Building(r.Def); // unknown building → KeyNotFoundException → DataMismatch
            // A ruin's id is a destroyed building's: never a standing one, never a future one.
            if (r.Id <= 0 || r.Id >= d.NextBuildingId || w.GetBuilding(new BuildingId(r.Id)) is not null || w.GetRuin(new BuildingId(r.Id)) is not null)
                throw new InvalidDataException("Ruin id out of range or taken.");
            if (r.Level < 1 || r.Level > def.Levels.Count + 1) throw new InvalidDataException("Ruin level out of range.");
            w.AddRuinFromSave(new Ruin
            {
                Id = new BuildingId(r.Id), DefId = r.Def, Level = r.Level, Position = r.Position, Rotation = r.Rotation,
                Footprint = w.BuildingFootprint(def, r.Position, r.Rotation), Day = r.Day, Cause = r.Cause,
                Clearing = RestoreSite(r.Clearing),
            });
        }

        foreach (var (x, away) in d.Settlers.Select(x => (x, false)).Concat(d.Away.Select(x => (x, true))))
        {
            var raceDef = w.Defs.Race(x.Race);
            if (x.Needs.Length != w.Defs.Needs.Count) throw new InvalidDataException("The list of needs changed.");
            var appearance = x.Appearance ?? AppearanceTypes.For(raceDef, w.Seed, x.Id);
            // People of games before ages are as old as newcomers are.
            var life = w.Defs.Population.Life;
            var born = x.Born ?? d.Day - BirthRoll.AgeWithin(life.NewcomerAge, w.Seed, x.Id) * life.DaysPerYear;
            if (!double.IsFinite(born) || born > d.Day + 1) throw new InvalidDataException("A settler is born in the future.");
            var s = new Settler(new SettlerId(x.Id), x.Name, x.Race, x.Position)
            {
                Appearance = appearance,
                Sex = x.Sex ?? BirthRoll.SexFor(appearance, w.Seed, x.Id),
                Born = born,
                PreviousPosition = x.PreviousPosition,
                Home = x.Home is { } h ? new BuildingId(h) : null,
                Workplace = x.Workplace is { } wp ? new BuildingId(wp) : null,
                CargoResource = x.CargoResource,
                CargoAmount = x.CargoAmount,
                StepIndex = x.StepIndex,
                Path = x.Path?.ToList(),
                PathIndex = x.PathIndex,
                Timer = x.Timer,
                StepStarted = x.StepStarted,
                Activity = x.Activity,
                Needs = x.Needs.ToArray(),
                Health = x.Health,
                Mood = x.Mood,
                Efficiency = x.Efficiency,
                ToolLife = x.ToolLife,
                Soldier = x.Soldier is { } q ? new SoldierInfo(q.Unit, q.Squad)
                {
                    OnDuty = q.OnDuty, GarrisonedIn = q.GarrisonedIn is { } g ? new BuildingId(g) : null, Cooldown = q.Cooldown,
                    Target = q.Target, RepathTimer = q.RepathTimer, PathGoal = q.PathGoal,
                } : null,
                Disease = x.Disease,
                DiseaseLeft = x.DiseaseLeft,
                ImmuneUntilDay = x.ImmuneUntilDay,
                Hiding = x.Hiding,
                HarmCause = x.HarmCause,
                Embassy = x.Embassy,
                Journeys = x.Journeys,
                Herbalist = x.Herbalist,
                Craft = x.Craft,
                Spouse = x.Spouse,
                Wound = x.Wound is { } wound
                    ? wound is { DaysLeft: >= 0, Worst: >= 0 and <= 1 } ? new Wound { DaysLeft = wound.DaysLeft, Treated = wound.Treated, Festering = wound.Festering, Worst = wound.Worst, Cause = wound.Cause }
                        : throw new InvalidDataException("Wound out of range.")
                    : null,
                Lame = x.Lame,
                Scar = x.Scar,
                Grief = x.Grief >= 0 ? x.Grief : throw new InvalidDataException("Grief out of range."),
                GriefFor = x.GriefFor,
                Carrier = x.Carrier is { } carrier ? new SettlerId(carrier) : null,
                MemorialDay = x.MemorialDay,
                Mother = x.Mother,
                Father = x.Father,
                Betrothed = x.Betrothed,
                WeddingDay = x.WeddingDay,
                DueAt = x.DueAt,
                ExpectsFrom = x.ExpectsFrom,
                LastBirthAt = x.LastBirthAt,
                LyingInUntil = x.LyingInUntil,
                Nursed = x.Nursed,
                Namesake = x.Namesake,
                CelebratedDay = x.CelebratedDay,
                Guardian = x.Guardian,
                NextChoreAt = x.NextChoreAt,
                // Trades that are gone from the definitions are forgotten.
                Skills = new((x.Skills ?? []).Where(k => w.Defs.Skill(k.Key) is not null).ToDictionary(k => k.Key, k => k.Value), StringComparer.Ordinal),
                Deeds = new(x.Deeds ?? [], StringComparer.Ordinal),
                SecretWork = x.SecretWork,
                Teacher = x.Teacher,
                NextLessonAt = x.NextLessonAt,
                Clan = x.Clan,
                FadesUntil = x.FadesUntil,
                Farewells = [.. x.Farewells ?? []],
                Heirloom = x.Heirloom,
                Nickname = x.Nickname,
                Temper = x.Temper,
            };
            s.Plan.AddRange(x.Plan);
            s.Reservations.AddRange(x.Reservations);
            if (away) w.RestoreAway(s);
            else w.RestoreSettler(s);
        }
        foreach (var b in d.Bodies ?? [])
        {
            _ = w.Defs.Race(b.Race); // unknown race → KeyNotFoundException → DataMismatch
            if (b.Id <= 0 || b.Id >= d.NextSettlerId || w.GetSettler(new SettlerId(b.Id)) is not null || w.GetBody(new SettlerId(b.Id)) is not null)
                throw new InvalidDataException("A body's id is out of range or taken.");
            w.LayDown(new Body
            {
                Id = new SettlerId(b.Id), Name = b.Name, RaceId = b.Race, Appearance = b.Appearance, Age = b.Age, Position = b.Position, DiedAt = b.DiedAt, Cause = b.Cause,
                Bearer = b.Bearer is { } bearer ? new SettlerId(bearer) : null, Carried = b.Carried,
            });
        }

        w.Climate.Season = d.Climate.Season;
        if (d.Climate.SnowStage < 0 || d.Climate.SnowStage > w.Defs.Climate.Ground.SnowStages.Count || !Enum.IsDefined(d.Climate.IceState))
            throw new InvalidDataException("Snow stage or ice out of range.");
        if (!(d.Climate.Wet is >= 0 and <= 1)) throw new InvalidDataException("Wetness out of range.");
        w.Climate.Wet = d.Climate.Wet;
        w.Climate.SnowStage = d.Climate.SnowStage;
        w.Climate.IceState = d.Climate.IceState;
        w.Climate.WeatherDay = d.Climate.WeatherDay;
        if (d.Climate.Season < 0 || d.Climate.Season >= w.Defs.Seasons.Count || d.Climate.Weather < 0 || d.Climate.Weather >= w.Defs.Weather.Count)
            throw new InvalidDataException("Seasons or weather changed.");
        if (d.Climate is { From: { } from, To: { } to })
        {
            w.Climate.Hold(Spell(w, from));
            w.Climate.ChangeTo(Spell(w, to), d.Climate.ChangeStart, d.Climate.ChangeTicks);
            if (d.Climate.ChangeTicks < 1 || to.Weather != d.Climate.Weather) throw new InvalidDataException("Weather change out of range.");
            w.Climate.From = Spell(w, from); // ChangeTo starts from the spell as it stands; the saved one is exact
            w.Climate.Next = d.Climate.Next is { } next ? Spell(w, next) : null;
            w.Climate.NextStart = d.Climate.NextStart;
            w.Climate.Blend = Math.Clamp((double)(tick - d.Climate.ChangeStart) / d.Climate.ChangeTicks, 0, 1);
        }
        else
            // A save from before weather fronts (format 7 and older): the saved weather holds.
            w.Climate.Hold(Systems.ClimateSystem.OldSpell(w.Defs, w.Seed, w.Day, d.Climate.Weather));
        if (d.Climate is { CoverDay: { } coverDay, SnowBefore: { } snowBefore, Snow: { } snowNow, IceBefore: { } iceBefore, Ice: { } iceNow })
        {
            if (new[] { snowBefore, snowNow, iceBefore, iceNow }.Any(v => v < 0 || v > 1))
                throw new InvalidDataException("Snow or ice out of range.");
            w.Climate.CoverDay = coverDay;
            w.Climate.SnowBefore = snowBefore;
            w.Climate.Snow = snowNow;
            w.Climate.IceBefore = iceBefore;
            w.Climate.Ice = iceNow;
        }
        else
        {
            // A save from before snow and ice were kept (format 4 and older).
            Systems.ClimateSystem.Replay(w.Defs, w.Seed, w.Climate, w.Day, w.Creative);
        }

        w.SetResearch(d.Research.Current);
        foreach (var (k, v) in d.Research.Progress) w.Research.Progress[k] = v;
        foreach (var t in d.Research.Done) w.Research.Done.Add(t);

        w.Stats.Restore(d.Stats.ProducedToday, d.Stats.ConsumedToday, d.Stats.ProducedTotal, d.Stats.ConsumedTotal,
            d.Stats.ArrivalsToday, d.Stats.DeathsToday, d.Stats.TotalArrivals, d.Stats.TotalDeaths,
            d.Stats.History.Select(h => h.ToRecord()));
        w.Stats.TotalBirths = d.Stats.TotalBirths;
        w.Stats.RestoreSpoiled(d.Stats.SpoiledToday, d.Stats.SpoiledTotal);

        foreach (var (k, v) in d.Market.SellFactor) w.Market.SellFactor[k] = v;
        foreach (var (k, v) in d.Market.BuyFactor) w.Market.BuyFactor[k] = v;
        w.Market.CoinBalance = d.Market.CoinBalance;
        w.Market.LastRecoveryDay = d.Market.LastRecoveryDay;
        foreach (var (k, v) in d.TradeOrders) w.TradeOrders[k] = v;
        foreach (var c in d.Caravans)
        {
            var caravan = new Caravan(c.Id, c.Position, c.Exit, new BuildingId(c.Post))
            {
                PreviousPosition = c.PreviousPosition, Phase = c.Phase, Path = c.Path?.ToList(), PathIndex = c.PathIndex, Timer = c.Timer,
                Faction = c.Faction,
            };
            foreach (var (k, v) in c.Goods) caravan.Goods[k] = v;
            w.Caravans.Add(caravan);
        }
        w.LastCaravanDay = d.LastCaravanDay;
        w.LastTrade = d.LastTrade;

        foreach (var e in d.Enemies)
        {
            _ = w.Defs.Enemy(e.Def);
            w.RestoreEnemy(new Enemy(e.Id, e.Def, e.Raid, e.Position, e.Hp)
            {
                PreviousPosition = e.PreviousPosition, Cooldown = e.Cooldown, Path = e.Path?.ToList(), PathIndex = e.PathIndex,
                PathGoal = e.PathGoal, RepathTimer = e.RepathTimer, Leaving = e.Leaving, Stealing = e.Stealing,
                LootResource = e.LootResource, LootAmount = e.LootAmount,
                TargetSettler = e.TargetSettler is { } ts ? new SettlerId(ts) : null,
                TargetBuilding = e.TargetBuilding is { } tb ? new BuildingId(tb) : null,
            });
        }
        foreach (var r in d.Raids)
        {
            var raid = new Raid(r.Id, r.EventId, r.Enemy, r.Exit, r.StartSeconds) { Phase = r.Phase, Killed = r.Killed, InitialCount = r.InitialCount, Faction = r.Faction };
            raid.Members.AddRange(r.Members);
            foreach (var (k, v) in r.Stolen) raid.Stolen[k] = v;
            w.Raids.Add(raid);
        }
        foreach (var q in d.Squads)
        {
            var squad = new Squad(q.Id, q.Name, new BuildingId(q.Home)) { Order = q.Order, Levy = q.Levy };
            squad.Members.AddRange(q.Members.Select(m => new SettlerId(m)));
            w.Squads.Add(q.Id, squad);
        }
        w.EventLog.AddRange(d.EventLog);
        foreach (var (k, v) in d.EventLastDay) w.EventLastDay[k] = v;
        w.LastThreatDay = d.LastThreatDay;
        w.ForcedEvents.AddRange(d.ForcedEvents);
        w.LastEventRollDay = d.LastEventRollDay;
        RestoreDiplomacy(w, d.Diplomacy);
        var race = string.IsNullOrEmpty(d.PlayerRace) ? w.Defs.Start.Race : d.PlayerRace;
        _ = w.Defs.Race(race);
        w.PlayerRace = race;
        if (!string.IsNullOrEmpty(d.Difficulty)) w.Difficulty = w.Defs.Difficulty(d.Difficulty); // unknown → DataMismatch

        w.RefreshNavigation();
    }

    private static ConstructionSite? RestoreSite(SiteData? d)
    {
        if (d is null) return null;
        var site = new ConstructionSite(d.Required, d.WorkRequired);
        site.Restore(d.Delivered, d.Incoming, d.WorkDone);
        return site;
    }

    private static Stockpile? RestoreStock(StockData? d, bool foodOnly = false)
    {
        if (d is null) return null;
        var stock = new Stockpile(d.Capacity) { FoodOnly = foodOnly };
        stock.Restore(d.Amounts, d.ReservedOut, d.ReservedIn, d.Spoiling);
        return stock;
    }

    // ----- Utilities -----

    /// <summary>SHA-256 of the soil layer: made by the generator from seed and data, never changed by play.</summary>
    public static string MapFingerprint(TerrainMap map)
    {
        var bytes = new byte[map.Width * map.Height * 4 + 8];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 4), map.Width);
        BitConverter.TryWriteBytes(bytes.AsSpan(4, 4), map.Height);
        var i = 8;
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++, i += 4)
            BitConverter.TryWriteBytes(bytes.AsSpan(i, 4), map.SoilAt(x, y) + map.ElevationAt(x, y) * 1000f);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static SortedDictionary<string, int> Sorted(IEnumerable<KeyValuePair<string, int>> source)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, v) in source) d[k] = v;
        return d;
    }

    private static byte[] ToBytes(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++)
        {
            bytes[2 * i] = (byte)(values[i] & 0xFF);
            bytes[2 * i + 1] = (byte)(values[i] >> 8);
        }
        return bytes;
    }

    private static ushort[] ToUShorts(byte[] bytes)
    {
        if (bytes.Length % 2 != 0) throw new InvalidDataException("Odd deposit data length.");
        var values = new ushort[bytes.Length / 2];
        for (var i = 0; i < values.Length; i++) values[i] = (ushort)(bytes[2 * i] | (bytes[2 * i + 1] << 8));
        return values;
    }

    /// <summary>A deep copy, so a snapshot never shares mutable state with the running world.</summary>
    private static DiplomacyState CopyDiplomacy(DiplomacyState state) =>
        JsonSerializer.Deserialize<DiplomacyState>(JsonSerializer.Serialize(state, SaveFile.Json), SaveFile.Json)!;

    /// <summary>
    /// Saved factions replace the fresh ones the world started with; a faction the game data no longer
    /// knows means the save belongs to other game data. Without saved diplomacy (a migrated format-1 file)
    /// the factions start fresh.
    /// </summary>
    private static void RestoreDiplomacy(GameWorld w, DiplomacyState? saved)
    {
        if (saved is null) { w.Diplomacy.LastDay = w.Day; return; }
        var state = CopyDiplomacy(saved);
        foreach (var f in state.Factions.Concat(state.Fallen))
        {
            if (w.Defs.Factions.All(x => x.Id != f.Id)) throw new KeyNotFoundException($"unknown faction '{f.Id}'");
            f.Relations = new SortedDictionary<string, double>(f.Relations, StringComparer.Ordinal);
            if (f.Towns.Count == 0) throw new InvalidDataException($"faction '{f.Id}' has no towns");
            if (f.Towns is [{ Name: "", Population: var people }] && w.Diplomacy.Get(f.Id) is { } start)
            {
                // From before the world map: the towns every new game would have, with the people it had.
                var scale = people / start.Population;
                f.Towns = start.Towns;
                foreach (var t in f.Towns) t.Population *= scale;
                f.Home = start.Home;
            }
        }
        // Factions added to the game data since the save (not those left out of this game or fallen in it) join at their starting values.
        foreach (var fresh in w.Diplomacy.Factions)
            if (state.Find(fresh.Id) is null && !state.Absent.Contains(fresh.Id))
            {
                foreach (var old in state.Factions) old.Relations[fresh.Id] = fresh.Relations.GetValueOrDefault(old.Id);
                WorldMapRules.MakeRoom(w.Defs, fresh, state.Factions.SelectMany(f => f.Towns).Select(t => t.Position).ToList());
                fresh.Home = w.RoadEnd(fresh.Capital.Position);
                state.Factions.Add(fresh);
            }
        foreach (var e in state.Embassies) e.Loot = new SortedDictionary<string, int>(e.Loot, StringComparer.Ordinal);
        foreach (var b in state.Battles) b.Loot = new SortedDictionary<string, int>(b.Loot, StringComparer.Ordinal);
        w.Diplomacy = state;
    }
}
