using System.Linq;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Model;
using SiteDesignPro.Core.Symbols;
using Xunit;

namespace SiteDesignPro.Core.Tests
{
    /// <summary>Traffic signs from the user's SketchUp set: catalogue, choice in the element type and the plan symbol.</summary>
    public class TrafficSignTests
    {
        [Fact]
        public void TheCatalogueIsEmbeddedAndEverySignIsAChoiceOfTheType()
        {
            Assert.True(TrafficSigns.All.Count >= 150, "znakova: " + TrafficSigns.All.Count);
            Assert.Equal(TrafficSigns.All.Count, TrafficSigns.All.Select(s => s.Id).Distinct().Count());
            Assert.Equal(4, TrafficSigns.Groups.Count);
            ParameterDefinition p = TestSupport.Catalog.RequireType(TrafficSigns.TypeId).Parameter(TrafficSigns.Parameter)!;
            Assert.Equal(ParameterType.Enum, p.Type);
            Assert.Equal(new[] { TrafficSigns.None }.Concat(TrafficSigns.All.Select(s => s.Id)), p.Options);
            TrafficSign stop = TrafficSigns.Find("obavezno-zaustavljanje-stop")!;
            Assert.Equal("Obavezno zaustavljanje (STOP)", TestSupport.Catalog.OptionLabel(stop.Id));
            Assert.Null(TrafficSigns.Find("nema-takvog"));
        }

        [Fact]
        public void EverySignHasAFrontViewAboveTheGround()
        {
            foreach (TrafficSign s in TrafficSigns.All)
            {
                Assert.True(s.Width > 0.1 && s.PlateHeight > 0.05, s.Id);
                Assert.True(s.Bottom >= 0 && s.Top <= s.Height + 0.01, s.Id);
                Assert.NotEmpty(s.Layers);
                Assert.All(s.Layers.SelectMany(l => l.Faces).SelectMany(f => f.Loops), loop => Assert.True(loop.Count >= 3, s.Id));
            }
        }

        [Fact]
        public void ApplyingASignSetsItsPlateWithinTheLimits()
        {
            ElementType type = TestSupport.Catalog.RequireType(TrafficSigns.TypeId);
            foreach (TrafficSign s in TrafficSigns.All)
            {
                ParameterSet p = type.CreateDefaultParameters();
                TrafficSigns.Apply(s, p);
                Assert.Equal(s.Id, p.Text(TrafficSigns.Parameter));
                foreach (string key in new[] { "plateWidth", "plateHeight", "plateBottom", "postHeight" })
                {
                    ParameterDefinition d = type.Parameter(key)!;
                    double v = p.Number(key);
                    Assert.True(v >= (d.Min ?? double.MinValue) && v <= (d.Max ?? double.MaxValue), s.Id + " " + key + " = " + v);
                }

                Assert.Contains(p.Text("plateShape"), type.Parameter("plateShape")!.Options);
            }

            Assert.Equal("circle", TrafficSigns.Find("zabrana-saobracaja-u-jednom-smjeru")!.Shape);
            Assert.Equal("triangle", TrafficSigns.Find("opasnost-na-putu")!.Shape);
            Assert.Equal("rectangle", TrafficSigns.Find("parkiraliste")!.Shape);
        }

        [Fact]
        public void ChangingTheSignBringsItsOwnPlateButHeightEditsStay()
        {
            ElementType type = TestSupport.Catalog.RequireType(TrafficSigns.TypeId);
            ParameterSet p = type.CreateDefaultParameters();
            TrafficSigns.Apply(TrafficSigns.Find("opasnost-na-putu")!, p);
            p["postHeight"] = ParamValue.Of(3.5);
            Assert.False(TrafficSigns.FollowChoice("opasnost-na-putu", p));
            Assert.Equal(3.5, p.Number("postHeight"));

            p[TrafficSigns.Parameter] = ParamValue.Of("parkiraliste");
            Assert.True(TrafficSigns.FollowChoice("opasnost-na-putu", p));
            TrafficSign park = TrafficSigns.Find("parkiraliste")!;
            Assert.Equal(System.Math.Round(park.Width, 3), p.Number("plateWidth"), 3);
            Assert.Equal("rectangle", p.Text("plateShape"));
            Assert.False(TrafficSigns.FollowChoice("parkiraliste", p));
        }

        [Fact]
        public void ThePlanSymbolShowsTheSignInFrontOfThePost()
        {
            ElementType type = TestSupport.Catalog.RequireType(TrafficSigns.TypeId);
            ParameterSet p = type.CreateDefaultParameters();
            SymbolDrawing plain = SymbolLibrary.Build(type.Builder.Id, p, k => type.Parameter(k)?.Default.AsNumber() ?? double.NaN, type.Id);
            Assert.DoesNotContain(plain.Items, i => i is SymRegion);

            TrafficSigns.Apply(TrafficSigns.Find("opasnost-na-putu")!, p);
            SymbolDrawing d = SymbolLibrary.Build(type.Builder.Id, p, k => type.Parameter(k)?.Default.AsNumber() ?? double.NaN, type.Id);
            Assert.Equal("znak", d.Symbol);
            var regions = d.Items.OfType<SymRegion>().ToList();
            Assert.NotEmpty(regions);
            Assert.Contains(regions, r => r.R == 255 && r.G == 0 && r.B == 0);
            Box2 b = Box2.Empty;
            foreach (Vec2 v in regions.SelectMany(r => r.Loops).SelectMany(l => l))
            {
                b = b.Include(v);
            }

            Assert.True(b.MaxY < 0, "the picture is in front of the post (local -Y), the side the sign is read from");
            Assert.InRange(System.Math.Max(b.Width, b.Height), 1.19, 1.21);
            Assert.InRange((b.MinX + b.MaxX) / 2, -0.01, 0.01);

            ParameterSet other = p.Clone();
            TrafficSigns.Apply(TrafficSigns.Find("krivina-nalijevo")!, other);
            Assert.NotEqual(d.Hash, SymbolLibrary.Build(type.Builder.Id, other, k => type.Parameter(k)?.Default.AsNumber() ?? double.NaN, type.Id).Hash);
            other["iconSize"] = ParamValue.Of(2.0);
            SymbolDrawing big = SymbolLibrary.Build(type.Builder.Id, other, k => type.Parameter(k)?.Default.AsNumber() ?? double.NaN, type.Id);
            Assert.True(System.Math.Max(big.Bounds().Width, big.Bounds().Height) > 1.99);
        }
    }
}
