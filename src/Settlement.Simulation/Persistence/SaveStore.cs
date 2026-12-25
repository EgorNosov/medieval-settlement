using Settlement.Core.Defs;
using Settlement.Simulation.Engine;

namespace Settlement.Simulation.Persistence;

/// <summary>A slot in the save folder and what its header says (null header: empty or unreadable).</summary>
public sealed record SlotInfo(string Slot, bool Auto, SaveHeader? Header, string? Problem)
{
    public bool IsEmpty => Header is null && Problem is null;
}

/// <summary>
/// Save slots in one folder: manual slots <c>slot1…slotN</c> and autosaves <c>auto1…autoM</c>.
/// Autosaves rotate: each new one takes the oldest auto slot. Files are written to a temporary
/// name and then moved, so a crash while saving never leaves a half-written slot.
/// </summary>
public sealed class SaveStore
{
    public const string Extension = ".msave";

    public SaveStore(string directory, int manualSlots = 5, int autoSlots = 3)
    {
        if (manualSlots < 1 || autoSlots < 1) throw new ArgumentOutOfRangeException(nameof(manualSlots));
        Directory = directory;
        ManualSlots = manualSlots;
        AutoSlots = autoSlots;
    }

    public string Directory { get; }
    public int ManualSlots { get; }
    public int AutoSlots { get; }

    public string PathOf(string slot) => Path.Combine(Directory, slot + Extension);

    public IReadOnlyList<SlotInfo> List()
    {
        var slots = new List<SlotInfo>();
        for (var i = 1; i <= ManualSlots; i++) slots.Add(Info("slot" + i, false));
        for (var i = 1; i <= AutoSlots; i++) slots.Add(Info("auto" + i, true));
        return slots;
    }

    /// <summary>The game saved last, by hand or by itself: what "continue" goes on with. Null when nothing can be read.
    /// The time in the headers is "yyyy-MM-dd HH:mm", so it sorts as text; within a minute the later day of the game wins.</summary>
    public static SlotInfo? Latest(IEnumerable<SlotInfo> slots) => slots.Where(s => s.Header is not null)
        .OrderByDescending(s => s.Header!.SavedAt, StringComparer.Ordinal).ThenByDescending(s => s.Header!.Tick).FirstOrDefault();

    public SlotInfo Info(string slot, bool auto)
    {
        var path = PathOf(slot);
        if (!File.Exists(path)) return new SlotInfo(slot, auto, null, null);
        try
        {
            return new SlotInfo(slot, auto, SaveFile.ReadHeader(File.ReadAllBytes(path)), null);
        }
        catch (Exception ex) when (ex is SaveException or IOException)
        {
            return new SlotInfo(slot, auto, null, ex.Message);
        }
    }

    public void Save(GameSimulation sim, string slot, string savedAt = "")
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = PathOf(slot);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, SaveFile.Write(sim, savedAt));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Writes an autosave into the oldest (or first empty) auto slot; returns the slot used.</summary>
    public string AutoSave(GameSimulation sim, string savedAt = "")
    {
        var slot = NextAutoSlot();
        Save(sim, slot, savedAt);
        return slot;
    }

    /// <summary>The auto slot the next autosave goes to: the first empty one, else the one with the oldest file.</summary>
    public string NextAutoSlot()
    {
        string? oldest = null;
        var oldestTime = DateTime.MaxValue;
        for (var i = 1; i <= AutoSlots; i++)
        {
            var slot = "auto" + i;
            var path = PathOf(slot);
            if (!File.Exists(path)) return slot;
            var time = File.GetLastWriteTimeUtc(path);
            if (time < oldestTime) (oldest, oldestTime) = (slot, time);
        }
        return oldest!;
    }

    public GameSimulation Load(DefDatabase defs, string slot)
    {
        var path = PathOf(slot);
        if (!File.Exists(path)) throw new SaveException(SaveError.Missing, $"Slot {slot} is empty.");
        return SaveFile.Load(defs, File.ReadAllBytes(path));
    }

    public bool Delete(string slot)
    {
        var path = PathOf(slot);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }
}
