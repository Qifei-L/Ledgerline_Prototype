using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Application.Platform;

/// Copy the mutable objects in the ledger (payment terms, saved analyses, exchange adjustment records etc.) while the lock is held and hand the copy out:
/// the type and JSON are unchanged, but it is disconnected from the original object in the ledger, so changes outside the lock cannot reach the ledger.
public static class Snapshot
{
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate
    };

    public static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Options), Options)!;

    public static List<T> CopyAll<T>(IEnumerable<T> values) => values.Select(Copy).ToList();
}
