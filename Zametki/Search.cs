namespace Zametki;

public sealed partial class SearchIndex
{
    readonly Dictionary<string, Entry> items = new();
    public void Clear() { lock (items) { items.Clear(); Reset(); } }
    public void Put(Entry e) { lock (items) { items.TryGetValue(e.Id, out var prior); items[e.Id] = e; Update(prior, e); } }
    public Entry? Get(string id) { lock (items) return items.GetValueOrDefault(id); }
    public Entry[] All() { lock (items) return items.Values.ToArray(); }
    partial void Update(Entry? prior, Entry e);
    partial void Reset();
}
