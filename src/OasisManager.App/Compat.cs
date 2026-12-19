using System.Collections.Generic;

namespace OasisManager.App;

internal static class Compat
{
    public static TValue? GetValueOrDefault<TKey, TValue>(this IDictionary<TKey, TValue> dictionary, TKey key) =>
        dictionary.TryGetValue(key, out var value) ? value : default;

    public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
    { key = pair.Key; value = pair.Value; }
}

internal static class FolderDialog
{
    public static System.Windows.Forms.FolderBrowserDialog Create(string title) => new()
    { Description = title, ShowNewFolderButton = false };
}
