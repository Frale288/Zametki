namespace Zametki;

public record Hit(Entry Item, int Offset, int Length, double Score, string[] Terms);
public sealed partial class SearchIndex
{
    sealed record Document(string Text, int Start);
    readonly Dictionary<string, Document> docs = new();
    // Frequent trigrams use one bit per document instead of a hash slot per match.
    sealed class Posting
    {
        HashSet<int>? sparse = new();
        System.Collections.BitArray? bits;
        public int Count { get; private set; }
        public void Add(int id)
        {
            if (sparse != null)
            {
                if (sparse.Add(id)) Count++;
                if (Count < 128) return;
                bits = new System.Collections.BitArray(Math.Max(512, sparse.Max() + 1));
                foreach (var n in sparse) bits[n] = true;
                sparse = null; return;
            }
            if (id >= bits!.Length) bits.Length = Math.Max(bits.Length * 2, id + 1);
            if (!bits[id]) { bits[id] = true; Count++; }
        }
        public bool Remove(int id)
        {
            if (sparse != null) { if (!sparse.Remove(id)) return false; }
            else if (id >= bits!.Length || !bits[id]) return false;
            else bits[id] = false;
            Count--; return true;
        }
        public IEnumerable<int> Values()
        {
            if (sparse != null) { foreach (var n in sparse) yield return n; }
            else for (int i = 0; i < bits!.Length; i++) if (bits[i]) yield return i;
        }
    }
    readonly List<string> idsByNumber = new();
    readonly Dictionary<string, int> numbers = new();
    readonly Dictionary<int, Posting> postings = new();
    static string Norm(string text) => text.ToLowerInvariant().Replace('ё', 'е');
    static readonly Regex words = new(@"[\p{L}\p{Nd}]+", RegexOptions.Compiled);
    const string en = "qwertyuiop[]asdfghjkl;'zxcvbnm,.";
    const string ru = "йцукенгшщзхъфывапролджэячсмитьбю";
    static string Flip(string word) => new(word.Select(c => en.IndexOf(c) is int p && p >= 0 ? ru[p] : ru.IndexOf(c) is int q && q >= 0 ? en[q] : c).ToArray());
    static int Gram(string s, int i) => ((s[i] * 397) ^ s[i + 1]) * 397 ^ s[i + 2];
    partial void Reset() { docs.Clear(); postings.Clear(); idsByNumber.Clear(); numbers.Clear(); }
    partial void Update(Entry? prior, Entry e)
    {
        if (prior != null && prior.Title == e.Title && prior.Body == e.Body && prior.Folder == e.Folder && prior.Tags == e.Tags) return;
        if (!numbers.TryGetValue(e.Id, out int number)) { number = idsByNumber.Count; numbers.Add(e.Id, number); idsByNumber.Add(e.Id); }
        if (docs.TryGetValue(e.Id, out var old))
            for (int i = 0; i < old.Text.Length - 2; i++)
            {
                var g = Gram(old.Text, i); if (postings.TryGetValue(g, out var set) && set.Remove(number) && set.Count == 0) postings.Remove(g);
            }
        var meta = e.Title + "\n" + e.Folder + "\n" + e.Tags + "\n";
        string text = Norm(meta + e.Body);
        docs[e.Id] = new(text, meta.Length);
        for (int i = 0; i < text.Length - 2; i++)
        {
            int g = Gram(text, i);
            if (!postings.TryGetValue(g, out var set)) postings[g] = set = new();
            set.Add(number);
        }
    }
    // Use the smallest trigram posting, then verify every term against the text.
    Posting? Candidate(string q)
    {
        Posting? best = null;
        for (int i = 0; i < q.Length - 2; i++)
        {
            if (!postings.TryGetValue(Gram(q, i), out var set)) return new();
            if (best == null || set.Count < best.Count) best = set;
        }
        return best;
    }
    static bool Near(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (a.Length > b.Length) return Near(b, a);
        if (b.Length - a.Length > 1) return false;
        int i = 0; while (i < a.Length && a[i] == b[i]) i++;
        if (i == a.Length) return true;
        if (a.Length != b.Length) return a[i..].SequenceEqual(b[(i + 1)..]);
        return a[(i + 1)..].SequenceEqual(b[(i + 1)..]) ||
            (i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a[(i + 2)..].SequenceEqual(b[(i + 2)..]));
    }
    public List<Hit> Search(string query, string scope = "", bool archive = false, bool trash = false, CancellationToken cancel = default, bool fuzzy = true)
    {
        var terms = Norm(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct().Take(20).ToArray();
        var flipped = terms.Select(Flip).ToArray();
        (Entry e, Document d)[] source;
        lock (items)
        {
            IEnumerable<string> ids = items.Keys;
            if (terms.Length > 0)
            {
                var longest = Array.IndexOf(terms, terms.MaxBy(t => t.Length)!);
                if (!fuzzy)
                {
                    var a = Candidate(terms[longest]); var b = Candidate(flipped[longest]);
                    if (a != null && b != null) ids = a.Values().Union(b.Values()).Select(i => idsByNumber[i]);
                }
                else if (terms[longest].Length >= 7)
                {
                    // One adjacent swap destroys at most four trigrams. At least
                    // one of any five distinct positions still occurs verbatim.
                    var candidates = new HashSet<int>();
                    foreach (var text in new[] { terms[longest], flipped[longest] })
                    {
                        var grams = Enumerable.Range(0, text.Length - 2).Select(i => postings.GetValueOrDefault(Gram(text, i)));
                        foreach (var p in grams.OrderBy(g => g?.Count ?? 0).Take(5)) if (p != null) candidates.UnionWith(p.Values());
                    }
                    ids = candidates.Select(i => idsByNumber[i]);
                }
            }
            source = ids.Select(id => (items[id], docs[id])).ToArray();
        }
        var hits = new List<Hit>(Math.Min(source.Length, 10000));
        long now = DateTime.UtcNow.Ticks;
        foreach (var (e, d) in source)
        {
            cancel.ThrowIfCancellationRequested();
            if (e.Trash ? !trash : e.Archive && !archive) continue;
            if (scope == "notes" && !e.Note || scope == "pocket" && e.Note || scope.StartsWith("folder:") && e.Folder != scope[7..]) continue;
            int at = -1, len = 0; double score = 0; bool match = true;
            string[]? found = null;
            for (int i = 0; i < terms.Length; i++)
            {
                var term = terms[i]; int p = d.Text.IndexOf(term, StringComparison.Ordinal); double weight = 100;
                if (p < 0 && term != flipped[i]) { term = flipped[i]; p = d.Text.IndexOf(term, StringComparison.Ordinal); weight = 80; }
                if (p < 0 && fuzzy && term.Length >= 4)
                {
                    foreach (var part in words.EnumerateMatches(d.Text))
                    {
                        var token = d.Text.AsSpan(part.Index, part.Length);
                        if (Near(token, terms[i]) || Near(token, flipped[i])) { p = part.Index; term = token.ToString(); weight = 52; break; }
                    }
                }
                if (p < 0) { match = false; break; }
                if (term != terms[i])
                {
                    found ??= (string[])terms.Clone();
                    found[i] = term;
                }
                score += weight + (p < e.Title.Length ? 9 : 0) + (p == 0 || !char.IsLetterOrDigit(d.Text[p - 1]) ? 4 : 0);
                if (at < 0) { if (p < d.Start) p = d.Text.IndexOf(term, d.Start, StringComparison.Ordinal); if (p >= d.Start) { at = p - d.Start; len = term.Length; } }
            }
            if (!match) continue;
            score += Math.Min(5, Math.Log2(1 + e.Visits)) + 5d / (1 + Math.Max(0, now - Math.Max(e.Opened, e.Edited)) / (double)TimeSpan.TicksPerDay);
            hits.Add(new(e, at, len, score, found ?? terms));
        }
        hits.Sort(static (a, b) =>
        {
            int order = b.Score.CompareTo(a.Score);
            if (order != 0) return order;
            return Math.Max(b.Item.Opened, b.Item.Edited).CompareTo(Math.Max(a.Item.Opened, a.Item.Edited));
        });
        return hits;
    }
}
