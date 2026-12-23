namespace Wander.Core.Sfz;

public enum SfzProblemKind {
    /// <summary>An #include written with a $VARIABLE has to change.</summary>
    IncludeVariable,

    /// <summary>A default_path that is absolute or has a $VARIABLE has to change.</summary>
    DefaultPathFixed,

    /// <summary>The samples under one default_path would need different prefixes.</summary>
    DefaultPathSpread,

    /// <summary>A sample written with a $VARIABLE has to change.</summary>
    SampleVariable,

    /// <summary>A file shared by several roots would need different values.</summary>
    Shared,

    /// <summary>Two different insertions at one place.</summary>
    TwoInserts,

    /// <summary>The referenced file is on another drive: no relative path reaches it.</summary>
    OtherDrive,

    /// <summary>The edit falls in a file that does not move.</summary>
    NotMoved,

    /// <summary>The new path has characters the file's 8-bit encoding cannot hold.</summary>
    Encoding,
}


/// <summary>Why the paths of a move cannot be kept: the file and line the plan stumbled on.</summary>
public sealed record SfzProblem(SfzProblemKind Kind, string File, int Line, string Value) {
    public override string ToString() => $"{Kind}: {File}, line {Line}: {Value}";
}


/// <summary>One changed line of an edit; an insertion has no <see cref="Was"/>.</summary>
public sealed record SfzChange(int Line, string? Was, string Now);


/// <summary>New bytes for one moved SFZ file. Paths are Windows full paths, old and new place.</summary>
public sealed record SfzEdit(string OldPath, string NewPath, byte[] OldBytes, byte[] NewBytes, IReadOnlyList<SfzChange> Changes);


public sealed record SfzRelinkPlan(IReadOnlyList<SfzProblem> Problems, IReadOnlyList<SfzEdit> Edits);


/// <summary>
/// Keeps the references of moved SFZ files pointing where they pointed: the
/// port of the Abandon tool's <c>Plan</c>. Each moved root (a moved .sfz no
/// other file of the set includes) is walked with its includes by the root
/// rule (<see cref="SfzPath"/>); every working reference gets the value it
/// needs from the new place - <c>#include</c> and <c>default_path</c>
/// rewritten, and where there is no <c>default_path</c>, one inserted into
/// the root itself, else each <c>sample=</c> on its own. References broken
/// before the move are left alone. Only moving files are edited: anything
/// else the plan would need is a problem, as are $VARIABLES, absolute
/// default_path and other drives. Problems are values; the plan with
/// problems is not applied.
///
/// <para>
/// The plan runs in old coordinates: <paramref name="read"/> and
/// <paramref name="exists"/> answer for a path as it was before the move
/// (after the move the caller redirects them through the moves). The same
/// plan serves a copy - the copy gets the edits, the original stays.
/// </para>
/// </summary>
public static class SfzRelink {
    private const int MaxDepth = 20;


    /// <param name="moves">Old and new full paths, files or folders, as moved.</param>
    /// <param name="movedSfz">The SFZ files that move: the moved files themselves and those inside moved folders, old paths.</param>
    public static SfzRelinkPlan Plan(
        IReadOnlyList<(string From, string To)> moves,
        IReadOnlyList<string> movedSfz,
        Func<string, byte[]?> read,
        Func<string, bool> exists) {
        var lib = new Library(read, exists);
        var planner = new Planner(lib, moves.Select(m => (SfzPath.Norm(m.From), SfzPath.Norm(m.To))).ToList());
        foreach (string root in lib.Roots(movedSfz.Select(SfzPath.Norm))) {
            planner.Root(root);
        }

        return planner.Finish();
    }


    // --- Library: the moved files and what they include --------------------

    private sealed class Library {
        private readonly Func<string, byte[]?> _read;
        private readonly Func<string, bool> _exists;
        private readonly Dictionary<string, (string Path, SfzFile? File)> _files = new(StringComparer.OrdinalIgnoreCase);


        public Library(Func<string, byte[]?> read, Func<string, bool> exists) {
            _read = read;
            _exists = exists;
        }


        public bool Has(string path) => _exists(SfzPath.ToWindows(path));


        public SfzFile File(string path) => _files[path].File!;


        /// <summary>The SFZ file at this path under its own spelling, loading it on first ask; null when none.</summary>
        public string? Find(string path) {
            if (!_files.TryGetValue(path, out var hit)) {
                byte[]? data = SfzFile.IsSfzPath(path) ? _read(SfzPath.ToWindows(path)) : null;
                hit = (path, data is null ? null : SfzFile.Parse(data));
                _files[path] = hit;
            }

            return hit.File is null ? null : hit.Path;
        }


        /// <summary>The moved files no file of the set includes, by either rule.</summary>
        public List<string> Roots(IEnumerable<string> moved) {
            var candidates = moved.Select(Find).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>(candidates);
            var seen = new HashSet<string>(candidates, StringComparer.OrdinalIgnoreCase);
            while (queue.Count > 0) {
                string r = queue.Dequeue();
                foreach (var t in File(r).Tokens.Where(t => t.Kind == SfzTokenKind.Include)) {
                    if (SfzPath.IsAbsolute(t.Value)) {
                        continue;
                    }

                    string? target = Find(SfzPath.Join(SfzPath.DirName(r), t.Value));
                    if (target is not null && !SfzPath.SameAs(target, r)) {
                        included.Add(target);
                        if (seen.Add(target)) {
                            queue.Enqueue(target);
                        }
                    }
                }
            }

            var roots = candidates.Where(c => !included.Contains(c)).ToList();
            foreach (string root in roots) {
                Walk(root, ev => {
                    if (ev.Kind == EvKind.Include && ev.Target is not null && !SfzPath.SameAs(ev.Target, root)) {
                        included.Add(ev.Target);
                    }
                });
            }

            return candidates.Where(c => !included.Contains(c)).ToList();
        }


        /// <summary>A root with its includes in order. Events: include, control, default_path, sample.</summary>
        public void Walk(string root, Action<Ev> cb) {
            string folder = SfzPath.DirName(root);
            var defines = new Dictionary<string, string>(StringComparer.Ordinal);
            (string File, SfzToken Tok, string Value)? dp = null;

            void Go(string r, int depth, (string File, SfzToken Tok)? top) {
                if (depth > MaxDepth || Find(r) is null) {
                    return;
                }

                foreach (var k in File(r).Tokens) {
                    if (k.Kind == SfzTokenKind.Define) {
                        defines[k.Name] = k.Value;
                    } else if (k.Kind == SfzTokenKind.Header && k.Name == "control") {
                        dp = null;
                        cb(new Ev(EvKind.Control, r, k) { Top = top });
                    } else if (k.Kind == SfzTokenKind.Opcode && k.Name == "default_path") {
                        dp = (r, k, SfzPath.Expand(k.Value, defines));
                    } else if (k.Kind == SfzTokenKind.Opcode && k.Name == "sample") {
                        string v = SfzPath.Expand(k.Value, defines);
                        if (!v.StartsWith('*')) {
                            cb(new Ev(EvKind.Sample, r, k) { Value = v, Dp = dp, Top = top });
                        }
                    } else if (k.Kind == SfzTokenKind.Include) {
                        string v = SfzPath.Expand(k.Value, defines);
                        bool abs = SfzPath.IsAbsolute(v);
                        string? t = abs ? null : Find(SfzPath.Join(folder, v));
                        // A root moved by hand: the include is found from the including file's folder.
                        string? alt = t is not null || abs || SfzPath.SameAs(r, root) ? null : Find(SfzPath.Join(SfzPath.DirName(r), v));
                        var here = top ?? (r, k);
                        cb(new Ev(EvKind.Include, r, k) { Value = v, Target = t, Alt = alt, Top = here });
                        if ((t ?? alt) is { } next) {
                            Go(next, depth + 1, here);
                        }
                    }
                }
            }

            Go(root, 0, null);
        }
    }


    private enum EvKind {
        Include,
        Control,
        Sample,
    }


    private sealed record Ev(EvKind Kind, string File, SfzToken Tok) {
        public string Value { get; init; } = "";

        public string? Target { get; init; }

        public string? Alt { get; init; }

        public (string File, SfzToken Tok)? Top { get; init; }

        public (string File, SfzToken Tok, string Value)? Dp { get; init; }

        public string Base { get; set; } = "";

        public string Want { get; set; } = "";
    }


    // --- Planner -----------------------------------------------------------

    private sealed class Planner {
        private readonly Library _lib;
        private readonly List<(string From, string To)> _moves;
        private readonly Dictionary<(string File, int Start), (SfzToken Tok, Dictionary<string, string> Values)> _req = new();
        private readonly Dictionary<(string File, int Pos), (string Text, int Line)> _inserts = new();
        private readonly List<SfzProblem> _problems = new();


        public Planner(Library lib, List<(string From, string To)> moves) {
            _lib = lib;
            _moves = moves;
        }


        public void Root(string root) {
            string oldBase = SfzPath.DirName(root);
            string newBase = SfzPath.DirName(Mapped(root));
            bool moved = !string.Equals(Mapped(root), root, StringComparison.Ordinal);
            var events = new List<Ev>();
            _lib.Walk(root, events.Add);

            foreach (var ev in events.Where(e => e.Kind == EvKind.Include)) {
                if (SfzPath.IsAbsolute(ev.Value)) {
                    continue;
                }

                string? t = ev.Target ?? (moved ? ev.Alt : null);
                if (t is null) {
                    continue;
                }

                var tok = ev.Tok;
                if (SfzPath.SameAs(SfzPath.Join(newBase, ev.Value), Mapped(t))) {
                    Need(ev.File, tok, tok.Value, root);
                } else if (tok.Value.Contains('$')) {
                    Problem(SfzProblemKind.IncludeVariable, ev.File, tok);
                } else if (Rel(Mapped(t), newBase, tok.Value, ev.File, tok) is { } v) {
                    Need(ev.File, tok, v, root);
                }
            }

            // Samples in groups: by their default_path, or by the stretch without one.
            var groups = new Dictionary<string, (Ev? Seg, (string File, SfzToken Tok, string Value)? Dp, List<Ev> Samples)>();
            var order = new List<string>();
            Ev? seg = null;
            foreach (var ev in events) {
                if (ev.Kind == EvKind.Control) {
                    seg = ev;
                    continue;
                }
                if (ev.Kind != EvKind.Sample) {
                    continue;
                }

                string dp = ev.Dp?.Value ?? "";
                string old = SfzPath.Target(oldBase, dp, ev.Value);
                if (!_lib.Has(old)) {
                    string alt = SfzPath.Target(SfzPath.DirName(ev.File), dp, ev.Value);
                    if (!(moved && !SfzPath.IsAbsolute(old) && _lib.Has(alt))) {
                        continue;       // broken before - not touched
                    }

                    ev.Base = SfzPath.DirName(ev.File);
                    old = alt;
                } else {
                    ev.Base = oldBase;
                }
                ev.Want = Mapped(old);

                string key = ev.Dp is { } d
                    ? $"dp|{d.File}|{d.Tok.Start}"
                    : seg is null ? "start" : $"seg|{seg.File}|{seg.Tok.Start}";
                if (!groups.TryGetValue(key, out var g)) {
                    g = (ev.Dp is null ? seg : null, ev.Dp, new List<Ev>());
                    groups[key] = g;
                    order.Add(key);
                }
                g.Samples.Add(ev);
            }
            foreach (string key in order) {
                var g = groups[key];
                Samples(root, newBase, g.Seg, g.Dp, g.Samples);
            }
        }


        public SfzRelinkPlan Finish() {
            foreach (var ((file, _), q) in _req) {
                if (q.Values.Count > 1) {
                    Problem(SfzProblemKind.Shared, file, q.Tok, string.Join(" | ", q.Values.Keys));
                }
            }

            // Edits, per file: changed values and insertions.
            var spans = new Dictionary<string, List<(int Start, int End, string Text, SfzChange Change)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var ((file, start), q) in _req) {
                if (q.Values.Count != 1) {
                    continue;
                }

                string v = q.Values.Keys.First();
                if (v == q.Tok.Value) {
                    continue;
                }

                var list = Spans(spans, file);
                if (q.Tok.Name == "default_path" && v.Length == 0) {
                    var (a, b) = DropDefaultPath(_lib.File(file).Text, q.Tok);
                    list.Add((a, b, "", new SfzChange(q.Tok.Line, q.Tok.Value, "")));
                } else {
                    list.Add((start, q.Tok.End, v, new SfzChange(q.Tok.Line, q.Tok.Value, v)));
                }
            }
            foreach (var ((file, pos), ins) in _inserts) {
                Spans(spans, file).Add((pos, pos, ins.Text, new SfzChange(ins.Line, null, ins.Text.Trim())));
            }

            var edits = new List<SfzEdit>();
            foreach (var (file, list) in spans.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)) {
                string mapped = Mapped(file);
                int line = list.Min(s => s.Change.Line);
                if (string.Equals(mapped, file, StringComparison.Ordinal)) {
                    _problems.Add(new SfzProblem(SfzProblemKind.NotMoved, SfzPath.ToWindows(file), line, ""));
                    continue;
                }

                var sf = _lib.File(file);
                string text = Splice(sf.Text, list);
                if (sf.Encoding.CodePage == System.Text.Encoding.Latin1.CodePage && text.Any(c => c > '\u00FF')) {
                    _problems.Add(new SfzProblem(SfzProblemKind.Encoding, SfzPath.ToWindows(file), line, ""));
                    continue;
                }

                edits.Add(new SfzEdit(
                    SfzPath.ToWindows(file),
                    SfzPath.ToWindows(mapped),
                    sf.Data,
                    sf.Encode(text),
                    list.Select(s => s.Change).OrderBy(c => c.Line).ToList()));
            }

            return new SfzRelinkPlan(_problems, _problems.Count > 0 ? Array.Empty<SfzEdit>() : edits);
        }


        private string Mapped(string path) {
            foreach (var (a, b) in _moves) {
                if (SfzPath.SameAs(path, a)) {
                    return b;
                }
                if (path.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase)) {
                    return b + path[a.Length..];
                }
            }

            return path;
        }


        private void Need(string file, SfzToken tok, string value, string root) {
            var key = (file, tok.Start);
            if (!_req.TryGetValue(key, out var q)) {
                q = (tok, new Dictionary<string, string>(StringComparer.Ordinal));
                _req[key] = q;
            }
            q.Values.TryAdd(value, root);
        }


        private void Problem(SfzProblemKind kind, string file, SfzToken tok, string? value = null) {
            _problems.Add(new SfzProblem(kind, SfzPath.ToWindows(file), tok.Line, value ?? tok.Value));
        }


        private string? Rel(string target, string folder, string like, string file, SfzToken tok) {
            string? r = SfzPath.Relative(target, folder, like);
            if (r is null) {
                Problem(SfzProblemKind.OtherDrive, file, tok);
            }

            return r;
        }


        private static bool Fits(string newBase, string dp, IEnumerable<Ev> samples) {
            return samples.All(e => SfzPath.SameAs(SfzPath.Target(newBase, dp, e.Value), e.Want));
        }


        private void Samples(string root, string newBase, Ev? seg, (string File, SfzToken Tok, string Value)? dpOf, List<Ev> samples) {
            if (dpOf is { } d) {
                var (file, tok, val) = d;
                if (Fits(newBase, val, samples)) {
                    Need(file, tok, tok.Value, root);

                    return;
                }
                if (SfzPath.IsAbsolute(val) || tok.Value.Contains('$')) {
                    Problem(SfzProblemKind.DefaultPathFixed, file, tok);

                    return;
                }

                string? r = Rel(Mapped(SfzPath.Target(samples[0].Base, "", val)), newBase, tok.Value, file, tok);
                if (r is null) {
                    return;
                }

                char sep = tok.Value.Contains('\\') ? '\\' : '/';
                string newVal = r.Length > 0 && (tok.Value.EndsWith('/') || tok.Value.EndsWith('\\')) ? r + sep : r;
                if (Fits(newBase, newVal, samples)) {
                    Need(file, tok, newVal, root);
                } else {
                    Problem(SfzProblemKind.DefaultPathSpread, file, tok);
                }

                return;
            }

            samples = samples.Where(e => !SfzPath.IsAbsolute(e.Value)).ToList();
            if (samples.Count == 0 || Fits(newBase, "", samples)) {
                foreach (var e in samples) {
                    Need(e.File, e.Tok, e.Tok.Value, root);
                }

                return;
            }

            string sepText = samples.Any(e => e.Tok.Value.Contains('\\')) ? "\\" : "/";
            var bases = samples.Select(e => e.Base).Distinct(StringComparer.Ordinal).ToList();
            string? prefix = SfzPath.Relative(bases[0], newBase, sepText);
            if (prefix is not null) {
                string dp = prefix.Length > 0 ? prefix + sepText : "";
                if (bases.Count == 1 && Fits(newBase, dp, samples) && InsertDefaultPath(root, seg, samples, dp)) {
                    foreach (var e in samples) {
                        Need(e.File, e.Tok, e.Tok.Value, root);
                    }

                    return;
                }
            }

            // Otherwise each sample on its own line.
            foreach (var e in samples) {
                if (e.Tok.Value.Contains('$')) {
                    Problem(SfzProblemKind.SampleVariable, e.File, e.Tok);
                } else if (Rel(e.Want, newBase, e.Tok.Value, e.File, e.Tok) is { } v) {
                    Need(e.File, e.Tok, v, root);
                }
            }
        }


        /// <summary>A default_path for the stretch, put into the root; false when there is nowhere to put it.</summary>
        private bool InsertDefaultPath(string root, Ev? seg, List<Ev> samples, string dp) {
            var f = _lib.File(root);
            if (seg is null) {
                Add(root, 0, 1, "<control>" + f.Eol + "default_path=" + dp + f.Eol);

                return true;
            }
            if (SfzPath.SameAs(seg.File, root)) {
                Add(root, seg.Tok.End, seg.Tok.Line, f.Eol + "default_path=" + dp);

                return true;
            }

            // A <control> inside an included file: after the root's #include line, if no sample of that include needs it.
            if (seg.Top is not { } top || !SfzPath.SameAs(top.File, root) || samples.Any(e => e.Top == seg.Top)) {
                return false;
            }

            int end = f.Text.IndexOf('\n', top.Tok.End);
            int pos = end < 0 ? f.Text.Length : end + 1;
            string text = "<control> default_path=" + dp + f.Eol;
            if (end < 0) {
                text = f.Eol + text;
            }
            Add(root, pos, top.Tok.Line + 1, text);

            return true;
        }


        private void Add(string file, int pos, int line, string text) {
            if (_inserts.TryGetValue((file, pos), out var cur) && cur.Text != text) {
                _problems.Add(new SfzProblem(SfzProblemKind.TwoInserts, SfzPath.ToWindows(file), line, text.Trim()));
            }
            _inserts[(file, pos)] = (text, line);
        }


        private static List<(int, int, string, SfzChange)> Spans(
            Dictionary<string, List<(int, int, string, SfzChange)>> spans, string file) {
            if (!spans.TryGetValue(file, out var list)) {
                list = new();
                spans[file] = list;
            }

            return list;
        }


        /// <summary>
        /// An empty default_path is refused by sforzando, so the opcode goes:
        /// a new &lt;control&gt; resets the path anyway. A line left with only
        /// the &lt;control&gt; goes whole.
        /// </summary>
        private static (int Start, int End) DropDefaultPath(string t, SfzToken tok) {
            int st = tok.Start - "default_path=".Length;
            while (st > 0 && t[st - 1] is ' ' or '\t') {
                st--;
            }

            int lineA = t.LastIndexOf('\n', Math.Max(st - 1, 0)) + 1;
            if (st == 0) {
                lineA = 0;
            }
            int lineB = t.IndexOf('\n', tok.End);
            lineB = lineB < 0 ? t.Length : lineB + 1;
            string rest = (t[lineA..st] + t[tok.End..lineB]).Trim();

            return string.Equals(rest, "<control>", StringComparison.OrdinalIgnoreCase) ? (lineA, lineB) : (st, tok.End);
        }


        private static string Splice(string text, List<(int Start, int End, string Text, SfzChange Change)> spans) {
            var sb = new System.Text.StringBuilder();
            int last = 0;
            foreach (var s in spans.OrderBy(s => s.Start).ThenBy(s => s.End)) {
                sb.Append(text, last, s.Start - last);
                sb.Append(s.Text);
                last = s.End;
            }
            sb.Append(text, last, text.Length - last);

            return sb.ToString();
        }
    }
}
