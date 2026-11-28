namespace PalletPacker.Core;

/// <summary>
/// Euristica costruttiva "Extreme Points" (Crainic, Perboli, Tadei 2008).
/// I pacchi vengono posati uno alla volta, nell'ordine dato, nel punto estremo libero
/// più basso / più indietro / più a sinistra in cui stanno rispettando i vincoli:
/// dentro il pallet, nessuna sovrapposizione, appoggio minimo, peso massimo.
/// </summary>
public sealed class ExtremePointPacker
{
    private readonly PalletSpec _pallet;
    private readonly IReadOnlyList<BoxType> _types;
    private readonly (int Dx, int Dy, int Dz)[][] _orientations;

    public ExtremePointPacker(PalletSpec pallet, IReadOnlyList<BoxType> types)
    {
        _pallet = pallet;
        _types = types;
        _orientations = types.Select(Orientations).ToArray();
    }

    public PalletSpec Pallet => _pallet;
    public IReadOnlyList<BoxType> Types => _types;

    /// <summary>Tutte le orientazioni distinte ammesse per un tipo di pacco.</summary>
    public static (int Dx, int Dy, int Dz)[] Orientations(BoxType t)
    {
        var list = new List<(int, int, int)> { (t.Length, t.Width, t.Height), (t.Width, t.Length, t.Height) };
        if (!t.KeepUpright)
        {
            list.Add((t.Length, t.Height, t.Width));
            list.Add((t.Height, t.Length, t.Width));
            list.Add((t.Width, t.Height, t.Length));
            list.Add((t.Height, t.Width, t.Length));
        }
        return list.Distinct().ToArray();
    }

    /// <summary>Crea la sequenza "un elemento per pezzo" a partire dalle quantità.</summary>
    public static List<int> ExpandItems(IReadOnlyList<BoxType> types)
    {
        var items = new List<int>();
        for (int i = 0; i < types.Count; i++)
            for (int q = 0; q < types[i].Quantity; q++)
                items.Add(i);
        return items;
    }

    public PackResult Pack(IReadOnlyList<int> sequence)
    {
        var placed = new List<Placement>(sequence.Count);
        var unplaced = new List<int>();
        var points = new List<Point> { new(0, 0, 0) };
        var pointSet = new HashSet<Point> { new(0, 0, 0) };
        double weight = 0;

        bool TryPlace(int t)
        {
            var type = _types[t];
            if (weight + type.WeightKg > _pallet.MaxWeightKg + 1e-9) return false;

            points.Sort(ComparePoints);
            Placement? best = null;
            foreach (var p in points)
            {
                foreach (var (dx, dy, dz) in _orientations[t])
                {
                    if (!Fits(p, dx, dy, dz, type.Layer, placed, out int layer)) continue;
                    // A parità di punto preferisce l'orientazione più bassa (strati piatti e stabili),
                    // poi quella con la base più grande.
                    if (best is null || p.Z + dz < best.Top || (p.Z + dz == best.Top && dx * dy > best.Dx * best.Dy))
                        best = new Placement(t, type, placed.Count + 1, p.X, p.Y, p.Z, dx, dy, dz, layer);
                }
                if (best is not null) break;
            }
            if (best is null) return false;

            placed.Add(best);
            weight += type.WeightKg;
            UpdatePoints(points, pointSet, best, placed);
            return true;
        }

        foreach (int t in sequence)
            if (!TryPlace(t)) unplaced.Add(t);

        // Un pacco con strato obbligato può non trovare posto finché lo strato sotto non esiste:
        // si riprovano gli scartati finché qualcosa entra.
        bool progress = unplaced.Count > 0;
        while (progress)
        {
            progress = false;
            for (int i = 0; i < unplaced.Count; i++)
            {
                if (!TryPlace(unplaced[i])) continue;
                unplaced.RemoveAt(i--);
                progress = true;
            }
        }

        return new PackResult { Placements = placed, UnplacedTypeIndexes = unplaced, Pallet = _pallet, Types = _types };
    }

    /// <summary>
    /// Strato di un pacco posato in (x,y,z): 1 se appoggia sul pallet, altrimenti
    /// 1 + lo strato più alto tra i pacchi che ha sotto di sé.
    /// </summary>
    public static int LayerOf(int x, int y, int z, int dx, int dy, IEnumerable<Placement> placed)
    {
        if (z == 0) return 1;
        int below = 0;
        foreach (var b in placed)
            if (b.Top <= z && x < b.Right && b.X < x + dx && y < b.Back && b.Y < y + dy)
                below = Math.Max(below, b.Layer);
        return below + 1;
    }

    private static int ComparePoints(Point a, Point b)
    {
        int c = a.Z.CompareTo(b.Z);
        if (c != 0) return c;
        c = a.Y.CompareTo(b.Y);
        return c != 0 ? c : a.X.CompareTo(b.X);
    }

    private bool Fits(Point p, int dx, int dy, int dz, int requiredLayer, List<Placement> placed, out int layer)
    {
        layer = 0;
        if (p.X + dx > _pallet.Length || p.Y + dy > _pallet.Width || p.Z + dz > _pallet.MaxLoadHeight)
            return false;

        long supported = 0;
        int below = 0;
        foreach (var b in placed)
        {
            // Sovrapposizione in pianta?
            int ox = Math.Min(p.X + dx, b.Right) - Math.Max(p.X, b.X);
            if (ox <= 0) continue;
            int oy = Math.Min(p.Y + dy, b.Back) - Math.Max(p.Y, b.Y);
            if (oy <= 0) continue;

            if (b.Top <= p.Z)
            {
                below = Math.Max(below, b.Layer);
                if (b.Top == p.Z) supported += (long)ox * oy;
                continue;
            }
            // b è sopra (o attraversa) la posizione: collisione, oppure il pacco andrebbe infilato
            // sotto un pacco già posato, cosa impossibile caricando il pallet dall'alto.
            return false;
        }

        if (p.Z > 0 && supported < _pallet.MinSupportRatio * dx * dy - 1e-6) return false;

        layer = p.Z == 0 ? 1 : below + 1;
        return requiredLayer <= 0 || layer == requiredLayer;
    }

    private void UpdatePoints(List<Point> points, HashSet<Point> set, Placement n, List<Placement> placed)
    {
        // I punti finiti dentro il nuovo pacco non sono più validi.
        points.RemoveAll(p =>
        {
            bool inside = Inside(p, n);
            if (inside) set.Remove(p);
            return inside;
        });

        var right = new Point(n.Right, n.Y, n.Z);
        var back = new Point(n.X, n.Back, n.Z);
        var top = new Point(n.X, n.Y, n.Top);

        Span<Point> candidates =
        [
            right, right with { Y = ProjectY(right, placed) }, right with { Z = ProjectZ(right, placed) },
            back, back with { X = ProjectX(back, placed) }, back with { Z = ProjectZ(back, placed) },
            top, top with { X = ProjectX(top, placed) }, top with { Y = ProjectY(top, placed) },
        ];

        foreach (var c in candidates)
        {
            if (c.X >= _pallet.Length || c.Y >= _pallet.Width || c.Z >= _pallet.MaxLoadHeight) continue;
            if (set.Contains(c)) continue;
            bool covered = false;
            foreach (var b in placed)
                if (Inside(c, b)) { covered = true; break; }
            if (covered) continue;
            set.Add(c);
            points.Add(c);
        }
    }

    private static bool Inside(Point p, Placement b) =>
        p.X >= b.X && p.X < b.Right && p.Y >= b.Y && p.Y < b.Back && p.Z >= b.Z && p.Z < b.Top;

    // Proiezioni del punto verso l'origine fino al primo ostacolo (o alla parete del pallet).
    private static int ProjectZ(Point p, List<Placement> placed)
    {
        int best = 0;
        foreach (var b in placed)
            if (b.Top <= p.Z && b.Top > best && p.X >= b.X && p.X < b.Right && p.Y >= b.Y && p.Y < b.Back)
                best = b.Top;
        return best;
    }

    private static int ProjectY(Point p, List<Placement> placed)
    {
        int best = 0;
        foreach (var b in placed)
            if (b.Back <= p.Y && b.Back > best && p.X >= b.X && p.X < b.Right && p.Z >= b.Z && p.Z < b.Top)
                best = b.Back;
        return best;
    }

    private static int ProjectX(Point p, List<Placement> placed)
    {
        int best = 0;
        foreach (var b in placed)
            if (b.Right <= p.X && b.Right > best && p.Y >= b.Y && p.Y < b.Back && p.Z >= b.Z && p.Z < b.Top)
                best = b.Right;
        return best;
    }

    private readonly record struct Point(int X, int Y, int Z);
}
