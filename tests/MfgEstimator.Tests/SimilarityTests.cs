using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Similarity;
using Xunit;

namespace MfgEstimator.Tests;

public class SimilarityTests
{
    private static Part Plate(string material = "Aluminum 6061-T6", decimal x = 4, decimal y = 3, decimal z = 1) => new()
    {
        PartNumber = "PLATE", Material = material, ShapeClass = "Milled", BoundingXIn = x, BoundingYIn = y, BoundingZIn = z,
        Features =
        [
            new Feature { Type = "Hole", DiameterIn = 0.201m, DepthIn = 1, Count = 4, Through = true, ThreadCallout = "1/4-20 UNC" },
            new Feature { Type = "Pocket floor", DepthIn = 0.4m, AreaIn2 = 1.2m },
        ],
    };

    private static Part Shaft() => new()
    {
        PartNumber = "SHAFT", Material = "Steel 4140", ShapeClass = "Turned: 1 dia x 3.5 long, about Z",
        BoundingXIn = 1, BoundingYIn = 1, BoundingZIn = 3.5m,
        Features = [new Feature { Type = "Outside diameter", DiameterIn = 1, DepthIn = 2 }, new Feature { Type = "Outside diameter", DiameterIn = 0.75m, DepthIn = 1 }],
    };

    [Fact]
    public void Identical_parts_score_one()
    {
        var s = PartSimilarity.Compare(Plate(), Plate());
        Assert.Equal(1m, s.Score);
        Assert.Contains(s.Reasons, r => r.StartsWith("Same material"));
    }

    [Fact]
    public void A_plate_is_closer_to_a_slightly_bigger_plate_than_to_a_shaft()
    {
        var near = PartSimilarity.Compare(Plate(), Plate(x: 4.5m, y: 3.2m));
        var far = PartSimilarity.Compare(Plate(), Shaft());
        Assert.True(near.Score > 0.85m, $"near was {near.Score}");
        Assert.True(far.Score < 0.25m, $"far was {far.Score}");
    }

    [Fact]
    public void Size_does_not_depend_on_how_the_part_was_oriented()
    {
        Assert.Equal(1m, PartSimilarity.Compare(Plate(), Plate(x: 1, y: 4, z: 3)).Score);
    }

    [Fact]
    public void Same_material_family_counts_for_less_than_the_same_material()
    {
        var same = PartSimilarity.Compare(Plate(), Plate()).Score;
        var family = PartSimilarity.Compare(Plate(), Plate("Aluminum 7075-T6")).Score;
        var other = PartSimilarity.Compare(Plate(), Plate("Steel 4140")).Score;
        Assert.True(same > family && family > other);
        Assert.Equal(1m - PartSimilarity.MaterialWeight, other);
    }

    [Fact]
    public void Parts_that_only_share_a_material_are_a_weak_match()
    {
        var a = new Part { Material = "Aluminum 6061-T6" };
        var b = new Part { Material = "aluminum 6061-t6" };
        Assert.Equal(PartSimilarity.MaterialWeight, PartSimilarity.Compare(a, b).Score);
        Assert.Equal(0m, PartSimilarity.Compare(new Part(), new Part()).Score);
    }

    [Fact]
    public void The_embedded_text_leaves_out_who_the_part_is_for()
    {
        var part = Plate();
        part.PartNumber = "ACME-SECRET-001";
        string text = PartSimilarity.Fingerprint(part);
        Assert.DoesNotContain("ACME", text);
        Assert.Contains("Aluminum 6061-T6", text);
        Assert.Contains("4 x Hole dia 0.201 depth 1 through thread 1/4-20 UNC", text);
        Assert.Equal(PartSimilarity.Hash(text), PartSimilarity.Hash(PartSimilarity.Fingerprint(Plate())));
        Assert.NotEqual(PartSimilarity.Hash(text), PartSimilarity.Hash(PartSimilarity.Fingerprint(Plate(x: 5))));
    }

    [Fact]
    public void Vectors_survive_storage_and_compare_by_cosine()
    {
        float[] v = [0.5f, -1.25f, 3f];
        Assert.Equal(v, PartSimilarity.FromBytes(PartSimilarity.ToBytes(v)));
        Assert.Equal(1.0, PartSimilarity.Cosine(v, v)!.Value, 6);
        Assert.Equal(0.0, PartSimilarity.Cosine([1f, 0f], [0f, 1f])!.Value, 6);
        Assert.Null(PartSimilarity.Cosine([1f, 0f], [1f, 0f, 0f]));   // different models, never compared
    }

    [Fact]
    public void An_embedding_score_is_blended_in_only_when_there_is_one()
    {
        Assert.Equal(0.5m, PartSimilarity.Combine(0.5m, null));
        Assert.Equal(0.625m, PartSimilarity.Combine(0.5m, 1.0));
        Assert.Equal(0.375m, PartSimilarity.Combine(0.5m, -0.4));
    }
}
