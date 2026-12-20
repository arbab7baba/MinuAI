using System.Text.Json;

namespace MinuAI.Core.Licensing;

/// <summary>JSON-backed list of issued licenses, used by the license server.</summary>
public sealed class LicenseStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _path;
    private readonly object _gate = new();
    private List<LicenseRecord> _items;

    public LicenseStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _path = Path.Combine(dataDir, "licenses.json");
        _items = Load();
    }

    public string Path_ => _path;

    public List<LicenseRecord> All()
    {
        lock (_gate) return _items.Select(Clone).ToList();
    }

    public LicenseRecord? Find(string? key)
    {
        var hash = LicenseKeyFormat.Hash(key);
        if (hash.Length == 0) return null;
        lock (_gate) return _items.FirstOrDefault(r => r.KeyHash == hash) is { } found
            ? Clone(found)
            : null;
    }

    public LicenseRecord? FindById(string id)
    {
        lock (_gate) return _items.FirstOrDefault(r => r.Id == id) is { } found
            ? Clone(found)
            : null;
    }

    public (LicenseRecord Record, string Key) Create(
        string customer, string email, int seats, DateTimeOffset? expiresAt,
        string? machine, IReadOnlyList<string>? features = null)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var key = LicenseKeyFormat.NewKey();
            var record = new LicenseRecord
            {
                KeyHash = LicenseKeyFormat.Hash(key),
                KeyHint = LicenseKeyFormat.Hint(key),
                Customer = customer,
                Email = email,
                Seats = Math.Max(1, seats),
                ExpiresAt = expiresAt,
                Features = features is { Count: > 0 } ? features.ToList() : new List<string> { "*" }
            };
            if (!string.IsNullOrWhiteSpace(machine))
                record.Machines.Add(Licensing.MachineId.Normalize(machine));

            lock (_gate)
            {
                if (_items.Any(r => r.KeyHash == record.KeyHash)) continue;
                _items.Add(record);
                SaveLocked();
                return (Clone(record), LicenseKeyFormat.Format(LicenseKeyFormat.Normalize(key)));
            }
        }
        throw new InvalidOperationException("could not generate a unique license key");
    }

    public bool Revoke(string id, bool revoked = true)
    {
        lock (_gate)
        {
            var record = _items.FirstOrDefault(r => r.Id == id);
            if (record is null) return false;
            record.Revoked = revoked;
            SaveLocked();
            return true;
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(r => r.Id == id);
            if (removed == 0) return false;
            SaveLocked();
            return true;
        }
    }

    /// <summary>Binds a machine to the license. Returns null on success, else an error code.</summary>
    public string? BindMachine(string id, string machineId)
    {
        var normalized = Licensing.MachineId.Normalize(machineId);
        if (normalized.Length == 0) return "machine_required";
        lock (_gate)
        {
            var record = _items.FirstOrDefault(r => r.Id == id);
            if (record is null) return "license_not_found";
            if (record.Machines.Contains(normalized)) return null;
            if (record.Machines.Count >= record.Seats) return "seat_limit";
            record.Machines.Add(normalized);
            SaveLocked();
            return null;
        }
    }

    public bool UnbindMachine(string id, string machineId)
    {
        var normalized = Licensing.MachineId.Normalize(machineId);
        lock (_gate)
        {
            var record = _items.FirstOrDefault(r => r.Id == id);
            if (record is null) return false;
            var removed = record.Machines.RemoveAll(m => m == normalized);
            if (removed > 0) SaveLocked();
            return removed > 0;
        }
    }

    /// <summary>Frees every seat on a license; returns how many machines were released.</summary>
    public int ReleaseMachines(string id)
    {
        lock (_gate)
        {
            var record = _items.FirstOrDefault(r => r.Id == id);
            if (record is null) return 0;
            var count = record.Machines.Count;
            if (count > 0)
            {
                record.Machines.Clear();
                SaveLocked();
            }
            return count;
        }
    }

    private List<LicenseRecord> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new List<LicenseRecord>();
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<List<LicenseRecord>>(json, Json)
                ?? new List<LicenseRecord>();
        }
        catch
        {
            return new List<LicenseRecord>();
        }
    }

    private void SaveLocked()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_items, Json));
        File.Move(temp, _path, overwrite: true);
    }

    private static LicenseRecord Clone(LicenseRecord record) => new()
    {
        Id = record.Id,
        KeyHash = record.KeyHash,
        KeyHint = record.KeyHint,
        Customer = record.Customer,
        Email = record.Email,
        Seats = record.Seats,
        CreatedAt = record.CreatedAt,
        ExpiresAt = record.ExpiresAt,
        Revoked = record.Revoked,
        Machines = record.Machines.ToList(),
        Features = record.Features.ToList()
    };
}
