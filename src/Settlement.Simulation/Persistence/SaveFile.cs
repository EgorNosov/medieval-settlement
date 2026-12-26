using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Settlement.Core.Defs;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Persistence;

public enum SaveError
{
    /// <summary>Not a save file, or the header cannot be read.</summary>
    NotASave,
    /// <summary>The body does not match its checksum: the file was damaged or edited.</summary>
    Corrupted,
    /// <summary>Saved by a newer version of the game.</summary>
    UnsupportedVersion,
    /// <summary>The save refers to game data (buildings, map, needs…) that changed since.</summary>
    DataMismatch,
    /// <summary>No file in this slot.</summary>
    Missing,
}

public sealed class SaveException(SaveError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public SaveError Error { get; } = error;
}

/// <summary>
/// Save file layout (docs/ARCHITECTURE.md §7):
/// <code>
/// MSAVE\n
/// {header JSON}\n          ← version, seed, tick, day, population, mode, SHA-256 of the body
/// GZip(body JSON)          ← <see cref="SaveModel"/>
/// </code>
/// The header stays readable without unpacking, so the load menu lists slots quickly.
/// </summary>
public static class SaveFile
{
    public const int FormatVersion = 29;
    private static readonly byte[] Magic = "MSAVE\n"u8.ToArray();

    public static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static byte[] Write(GameSimulation sim, string savedAt = "")
    {
        var model = Snapshot.Capture(sim);
        var body = Compress(JsonSerializer.SerializeToUtf8Bytes(model, Json));
        var header = new SaveHeader
        {
            Version = FormatVersion,
            Seed = model.Seed,
            Tick = model.Tick,
            Day = model.World.Day,
            Population = model.World.Settlers.Count,
            Creative = model.World.Creative.Enabled,
            Nickname = FameRules.Nickname(sim.World),
            SavedAt = savedAt,
            Checksum = Convert.ToHexStringLower(SHA256.HashData(body)),
        };
        using var ms = new MemoryStream();
        ms.Write(Magic);
        ms.Write(JsonSerializer.SerializeToUtf8Bytes(header, Json));
        ms.WriteByte((byte)'\n');
        ms.Write(body);
        return ms.ToArray();
    }

    public static SaveHeader ReadHeader(byte[] file) => Split(file).Header;

    /// <summary>Checks the file and unpacks its body. Throws <see cref="SaveException"/>.</summary>
    public static SaveModel ReadModel(byte[] file)
    {
        var (header, body) = Split(file);
        if (header.Version > FormatVersion)
            throw new SaveException(SaveError.UnsupportedVersion, $"Save format {header.Version} is newer than {FormatVersion}.");
        if (Convert.ToHexStringLower(SHA256.HashData(body)) != header.Checksum)
            throw new SaveException(SaveError.Corrupted, "The save file is damaged (checksum mismatch).");
        try
        {
            var json = Decompress(body);
            var root = JsonNode.Parse(json)?.AsObject() ?? throw new JsonException("empty body");
            // Older files are brought up to date one version at a time (v1 → v2 → …).
            for (var version = Math.Max(1, header.Version); version < FormatVersion; version++) Migrate(version, root);
            return root.Deserialize<SaveModel>(Json) ?? throw new JsonException("empty body");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
        {
            throw new SaveException(SaveError.Corrupted, "The save body cannot be read: " + ex.Message, ex);
        }
    }

    /// <summary>Changes a format-<paramref name="from"/> body into format <paramref name="from"/> + 1.</summary>
    private static void Migrate(int from, JsonObject root)
    {
        switch (from)
        {
            case 1:
                // v2 adds factions and diplomacy (stage 7). A v1 game gets the factions at their
                // starting values; caravans and raids of v1 belong to no faction.
                if (root["World"] is JsonObject world) world["Diplomacy"] = null;
                break;
            case 2:
                // v3 (stage 8) records the founders' race; before races there was one, the first settler's.
                if (root["World"] is JsonObject w3)
                {
                    var first = (w3["Settlers"] as JsonArray)?.FirstOrDefault()?["Race"]?.GetValue<string>();
                    if (first is not null) w3["PlayerRace"] = first; // none: the loader uses start.json's race
                }
                break;
            case 3:
                // v4 (redesign R6) stores each settler's visual appearance type. A v3 settler has
                // none; the loader derives it from the world seed and the settler id, which is the
                // value the settler would have got when born, so the body needs no change here.
                break;
            case 4:
                // v5 (redesign R7) keeps the snow cover and the ice. A v4 body has neither; the
                // loader replays the last year's climate (Snapshot.Restore), so nothing changes here.
                break;
            case 5:
                // v6 (redesign R8) keeps the creative time of day and each home's hearth. A v5 game
                // follows the clock and its hearths are cold until fuel is used again: no change here.
                break;
            case 6:
                // v7 (redesign R9) keeps each building's wear and soot. A v6 building is as good as
                // new and clean (0, the loader's default), so nothing changes here.
                break;
            case 7:
                // v8 (redesign R10) keeps weather fronts: the spells, the change under way and the
                // one planned. A v7 body has the day's weather only; the loader holds it at its
                // middle strength (ClimateSystem.OldSpell), so nothing changes here.
                break;
            case 8:
                // v9 (food balance) lets farms reckon their own limit. A v8 farm keeps the number it
                // had; the one every farm got when built (300) was nobody's choice and gives way.
                if (root["World"]?["Buildings"] is JsonArray buildings)
                    foreach (var b in buildings.OfType<JsonObject>())
                        if (b["Def"]?.GetValue<string>() == "farm" && b["StockLimit"]?.GetValue<int>() == 300)
                            b["AutoLimit"] = true;
                break;
            case 9:
                // v10 records the difficulty; games before the choice were of the default one (the loader sees to it).
                break;
            case 10:
                // v11 (factions Ф1) puts factions' towns on a world map. A v10 faction had only the number
                // of its people: it goes into one nameless town, and the loader spreads it over the real ones.
                if (root["World"]?["Diplomacy"]?["Factions"] is JsonArray factions)
                    foreach (var f in factions.OfType<JsonObject>())
                    {
                        f["Towns"] = new JsonArray(new JsonObject { ["Name"] = "", ["Population"] = f["Population"]?.GetValue<double>() ?? 0 });
                        f.Remove("Population");
                    }
                break;
            case 11:
                // v12 (factions Ф2) adds what factions remember and what is known of them; before that nothing was
                // recorded, so the attitude of an old game shows as "things long past". War bands now walk for days.
                break;
            case 12:
                // v13 (factions Ф3) adds embassies, the settlers away with them and caravans on the world map: none in older games.
                break;
            case 13:
                // v14 (factions Ф4) adds loans, protection, guests, planted forest and what settlers learnt: none in older games.
                break;
            case 14:
                // v15 (factions Ф5) adds the monastery, the horde and the brotherhood (the loader lets them in at their
                // starting values, on free ground of the world map), marriages, crafts learnt and groves: none in older games.
                break;
            case 15:
                // v16 (factions Ф6) adds campaigns, towns that pay tribute, fallen factions and reports of battles: none in older games.
                break;
            case 16:
                // v17 (factions Ф7) adds towns that keep watch, the revenge of the fallen and the feast after a victory. The fallen of older games stay quiet.
                break;
            case 17:
                // v18 (factions Ф8) adds the tales of the player's deeds: older games start with a clean name.
                break;
            case 18:
                // v19 (factions Ф9) adds songs, alms and the nickname: none in older games.
                break;
            case 19:
                // v20 (realism С1) adds spoilage, seed and tired soil: older fields are rested and fully sown.
                break;
            case 20:
                // v21 (realism С2) adds wounds, the dead, graves and mourning: none in older games.
                break;
            case 21:
                // v22 adds the wounded in somebody's arms and the day of memory: none in older games.
                break;
            case 22:
                // v23 (realism С3) adds the sex and the day of birth: Snapshot gives them to people of older games.
                break;
            case 23:
                // v24 (С3) adds families: nobody is promised, expecting or a child in older games.
                break;
            case 24:
                // v25 (С3) adds who took an orphan in and the next chore of a child: nobody and at once in older games.
                break;
            case 25:
                // v26 (С3) adds skill in the trades, teachers and families: everybody of an older game is a novice; lines are found by the first day.
                break;
            case 26:
                // v27 (С3) adds deeds, names after them, the secrets of trades and the forest warning: none in older games.
                break;
            case 27:
                // v28 (С3) adds old age, nicknames, the dead of the family trees and the stories of families: they begin with the first day here.
                break;
            case 28:
                // v29 (С3) adds farewells, what the old leave behind and the council of elders: none yet in older games.
                break;
            default:
                throw new SaveException(SaveError.UnsupportedVersion, $"No migration from save format {from}.");
        }
    }

    public static GameSimulation Load(DefDatabase defs, byte[] file) => Snapshot.Restore(defs, ReadModel(file));

    private static (SaveHeader Header, byte[] Body) Split(byte[] file)
    {
        if (file.Length < Magic.Length || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new SaveException(SaveError.NotASave, "Not a save file.");
        var end = Array.IndexOf(file, (byte)'\n', Magic.Length);
        if (end < 0) throw new SaveException(SaveError.NotASave, "Save header is cut off.");
        SaveHeader? header;
        try
        {
            header = JsonSerializer.Deserialize<SaveHeader>(file.AsSpan(Magic.Length, end - Magic.Length), Json);
        }
        catch (JsonException ex)
        {
            throw new SaveException(SaveError.NotASave, "Save header cannot be read: " + ex.Message, ex);
        }
        if (header is null) throw new SaveException(SaveError.NotASave, "Empty save header.");
        return (header, file[(end + 1)..]);
    }

    private static byte[] Compress(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(data);
        return ms.ToArray();
    }

    private static byte[] Decompress(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gz.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Body JSON as text, for tests and debugging.</summary>
    public static string ToJson(SaveModel model) => Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(model, Json));
}
