using Godot;
using System.Collections.Generic;

namespace Pepperoni;

public sealed class PizzaReport
{
    public string Kind;
    public float Quality;               // 0..1
    public int Stars;                   // 1..5
    public readonly List<string> Praise = new();
    public readonly List<string> Tips = new();
}

/// <summary>
/// Looks at the finished pizza the way a pizzaiolo would: size and shape,
/// a thin base with a proper crust, sauce to (but not over) the edge, the
/// right amount of cheese, toppings spread out, and how well proofed the
/// dough was. Gentle by design: a cozy game should mostly say nice things.
/// </summary>
public static class PizzaGrader
{
    public static PizzaReport Grade(Pizza pizza, DoughBall ball, Catalog catalog)
    {
        var r = new PizzaReport();
        var dough = pizza.Dough;
        float score = 0f;

        float d = dough.DiameterCm;
        score += 0.12f * Band(d, 27f, 33f, 9f, r, "Lovely size.", d < 27f ? "Stretch it a bit wider, about 30 cm." : "A bit too wide, the base gets thin and fragile.");
        score += 0.10f * Note(dough.Roundness, 0.8f, r, "Beautifully round.", "Try rolling in a few directions to keep it round.");
        float baseMm = dough.CenterThicknessMm;
        score += 0.12f * Band(baseMm, 2.5f, 5.5f, 4f, r, "Thin, even base.", baseMm > 5.5f ? "The middle is quite thick: press or roll it thinner." : "The base is very thin, nearly see-through!");
        score += 0.08f * Band(dough.RimThicknessMm, 9f, 24f, 8f, r, "Puffy crust.", "Leave a thicker rim at the edge for a puffy crust.");

        score += 0.14f * Note(pizza.Sauce.Coverage / 0.85f, 1f, r, "Sauce all the way across.", "Spread the sauce further: some spots are bare.");
        score += 0.06f * Note(pizza.Sauce.CleanCrust / 0.7f, 1f, r, "Clean crust edge.", "Keep the sauce off the outer rim.");

        float radiusM = d * 0.005f;
        float cheeseDensity = pizza.Cheese.Count * Recipe.CheeseGramsPerShred / Mathf.Max(Mathf.Pi * radiusM * radiusM, 1e-4f);
        score += 0.14f * Band(cheeseDensity, 1300f, 2400f, 1500f, r, "Just the right amount of cheese.",
            cheeseDensity < 1300f ? "It could use more cheese." : "That's a cheese avalanche!");

        var counts = new Dictionary<string, int>();
        var positions = new List<Vector2>();
        foreach (Node n in pizza.ToppingsRoot.GetChildren())
        {
            if (n is not Topping t) continue;
            var xz = new Vector2(t.Position.X, t.Position.Z);
            if (pizza.DoughHeightAt(xz) <= 0f) continue; // fell off the pizza
            counts[t.Def.DisplayName] = counts.GetValueOrDefault(t.Def.DisplayName) + 1;
            positions.Add(xz);
        }
        score += 0.10f * ToppingScore(positions, r);

        score += 0.14f * Note(ball.ProofQuality, 0.95f, r, "Perfectly proofed dough.",
            ball.Proof < 0.75f ? "The dough needed more time to rise." : "The dough rose for too long.");

        r.Quality = Mathf.Clamp(score, 0f, 1f);
        r.Stars = Mathf.Clamp(1 + Mathf.RoundToInt(r.Quality * 4f), 1, 5);
        r.Kind = Classify(counts, catalog);
        return r;
    }

    public static string Classify(Dictionary<string, int> counts, Catalog catalog)
    {
        int total = 0;
        string top = null;
        int topCount = 0;
        bool meat = false;
        foreach (var (name, c) in counts)
        {
            total += c;
            if (c > topCount) { top = name; topCount = c; }
            foreach (var t in catalog.Toppings) if (t.DisplayName == name && t.IsMeat) meat = true;
        }
        if (total < 3) return Catalog.CheeseSlice;
        if (top == "Basil" && topCount >= total * 0.7f) return Catalog.Margherita;
        if (topCount >= total * 0.7f) return top;
        return meat ? Catalog.Supreme : Catalog.Veggie;
    }

    private static float ToppingScore(List<Vector2> pos, PizzaReport r)
    {
        if (pos.Count == 0) return 0.8f; // a plain cheese pizza is perfectly fine
        if (pos.Count < 6) { r.Tips.Add("A few more toppings would look generous."); return 0.6f; }
        Vector2 c = Vector2.Zero;
        foreach (var p in pos) c += p;
        c /= pos.Count;
        // Even spread: compare how many toppings sit in each quarter of the pizza.
        var quarters = new int[4];
        foreach (var p in pos) quarters[(p.X > c.X ? 1 : 0) + (p.Y > c.Y ? 2 : 0)]++;
        int min = int.MaxValue, max = 0;
        foreach (int q in quarters) { min = System.Math.Min(min, q); max = System.Math.Max(max, q); }
        float even = 1f - (max - min) / (float)pos.Count;
        if (even > 0.75f) r.Praise.Add("Toppings spread nicely, every slice gets some.");
        else r.Tips.Add("Spread the toppings out so every slice gets some.");
        return Mathf.Clamp(even * 1.1f, 0f, 1f);
    }

    // 1 inside [lo, hi], falling to 0 over `soft` outside it.
    private static float Band(float v, float lo, float hi, float soft, PizzaReport r, string good, string tip)
    {
        float s = v < lo ? 1f - (lo - v) / soft : v > hi ? 1f - (v - hi) / soft : 1f;
        s = Mathf.Clamp(s, 0f, 1f);
        if (s >= 0.999f) r.Praise.Add(good); else r.Tips.Add(tip);
        return s;
    }

    private static float Note(float v, float goodAt, PizzaReport r, string good, string tip)
    {
        float s = Mathf.Clamp(v, 0f, 1f);
        if (v >= goodAt) r.Praise.Add(good); else r.Tips.Add(tip);
        return s;
    }
}
