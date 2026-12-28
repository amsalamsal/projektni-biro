using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Model;
using SiteDesignPro.Core.Roads;
using Xunit;

namespace SiteDesignPro.Core.Tests
{
    /// <summary>
    /// Builds a set of junction situations the way the AutoCAD add-in does (bends rounded into the axis, then the
    /// network) and checks them; with SDP_ROAD_RENDER set, each one is also written as an SVG for looking at.
    /// </summary>
    public class RoadRenderTests
    {
        private static ElementCatalog Cat => TestSupport.Catalog;

        private static SiteElement S(string type, double[] xy, params (string Key, ParamValue Value)[] p)
        {
            ElementType t = Cat.RequireType(type);
            var pts = new List<Vec3>();
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                pts.Add(new Vec3(xy[i], xy[i + 1], 0));
            }

            bool closed = pts.Count > 3 && pts[0].XY.DistanceTo(pts[pts.Count - 1].XY) < 1e-6;
            if (closed)
            {
                pts.RemoveAt(pts.Count - 1);
            }

            var e = new SiteElement(Guid.NewGuid().ToString(), type, new PathGeometry(new Ring(pts), closed)) { Parameters = t.CreateDefaultParameters(), Label = "U" };
            foreach ((string key, ParamValue value) in p)
            {
                e.Parameters[key] = value;
            }

            // like the add-in: the bends of the drawn axis are rounded into the axis itself
            RoadSpec? spec = RoadElements.Spec(e, t);
            if (spec != null)
            {
                (List<Vec2> Points, List<double> Bulges)? r = RoadElements.RoundedAxis(pts.Select(q => q.XY).ToList(), pts.Select(_ => 0.0).ToList(), closed, spec);
                if (r != null)
                {
                    e.Geometry = new PathGeometry(new Ring(r.Value.Points.Select(q => q.WithZ(0)).ToList(), r.Value.Bulges), closed);
                }
            }

            return e;
        }

        private static SiteElement St(params double[] xy) => S(RoadElements.StreetType, xy);

        private static SiteElement St((string Key, ParamValue Value)[] p, params double[] xy) => S(RoadElements.StreetType, xy, p);

        private static (string Key, ParamValue Value)[] P(params (string Key, ParamValue Value)[] p) => p;

        private static (string, ParamValue) N(string key, double v) => (key, ParamValue.Of(v));

        private static SiteElement Ring(double r, params (string Key, ParamValue Value)[] p)
        {
            ElementType t = Cat.RequireType(RoadElements.StreetType);
            var circle = new Ring(new List<Vec3> { new Vec3(r, 0, 0), new Vec3(-r, 0, 0) }, new List<double> { 1, 1 });
            var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.StreetType, new PathGeometry(circle, true)) { Parameters = t.CreateDefaultParameters(), Label = "K" };
            e.Parameters["direction"] = ParamValue.Of("one_way");
            e.Parameters["lanesRight"] = ParamValue.Of(1.0);
            e.Parameters["laneWidth"] = ParamValue.Of(6.0);
            e.Parameters["sidewalkLeft"] = ParamValue.Of(0.0);
            e.Parameters["arrows"] = ParamValue.Of(false);
            foreach ((string key, ParamValue value) in p)
            {
                e.Parameters[key] = value;
            }

            return e;
        }

        public static IEnumerable<object[]> Scenarios()
        {
            double c60 = Math.Cos(Math.PI / 3), s60 = Math.Sin(Math.PI / 3), c30 = Math.Cos(Math.PI / 6), s30 = Math.Sin(Math.PI / 6);
            var bike = P(N("bikeLeft", 1.5), N("bikeRight", 1.5));
            var wide = P(N("lanesLeft", 2), N("lanesRight", 2));
            var list = new List<(string, SiteElement[])>
            {
                ("01_T_do_ose", new[] { St(-60, 0, 60, 0), St(0, 0, 0, 50) }),
                ("02_T_do_ivice", new[] { St(-60, 0, 60, 0), St(0, 3, 0, 50) }),
                ("03_T_preko_ose", new[] { St(-60, 0, 60, 0), St(0, -1.5, 0, 50) }),
                ("04_T_kratko_do_trotoara", new[] { St(-60, 0, 60, 0), St(0, 4.9, 0, 50) }),
                ("05_raskrsnica_90", new[] { St(-60, 0, 60, 0), St(0, -50, 0, 50) }),
                ("06_raskrsnica_60", new[] { St(-60, 0, 60, 0), St(-50 * c60, -50 * s60, 50 * c60, 50 * s60) }),
                ("07_raskrsnica_30", new[] { St(-70, 0, 70, 0), St(-60 * c30, -60 * s30, 60 * c30, 60 * s30) }),
                ("08_T_koso_45", new[] { St(-60, 0, 60, 0), St(0, 0, 40, 40) }),
                ("09_Y_tri_kraka", new[] { St(0, 0, 50, 0), St(0, 0, -50 * c60, 50 * s60), St(0, 0, -50 * c60, -50 * s60) }),
                ("10_nastavak_ravno", new[] { St(-60, 0, 0, 0), St(0, 0, 60, 0) }),
                ("11_nastavak_pod_uglom", new[] { St(-60, 0, 0, 0), St(0, 0, 50, 30) }),
                ("12_nastavak_10_stepeni", new[] { St(-60, 0, 0, 0), St(0, 0, 60 * Math.Cos(0.1745), 60 * Math.Sin(0.1745)) }),
                ("13_ugao_L_dvije_ulice", new[] { St(-60, 0, 0, 0), St(0, 0, 0, 50) }),
                ("14_siroka_i_uska", new[] { St(wide, -60, 0, 60, 0), St(0, 0, 0, 50) }),
                ("15_staze_raskrsnica", new[] { St(bike, -60, 0, 60, 0), St(bike, 0, -50, 0, 50) }),
                ("16_staza_samo_glavna_T", new[] { St(bike, -60, 0, 60, 0), St(0, 0, 0, 50) }),
                ("17_staza_samo_sporedna_T", new[] { St(-60, 0, 60, 0), St(bike, 0, 0, 0, 50) }),
                ("18_trotoar_jedna_strana", new[] { St(P(N("sidewalkRight", 0)), -60, 0, 60, 0), St(P(N("sidewalkLeft", 0)), 0, -50, 0, 50) }),
                ("19_krivina_i_T_na_kosom", new[] { St(-60, 0, 0, 0, 40, 40, 100, 40), St(20, 20, 50, -10) }),
                ("20_T_odmah_iza_krivine", new[] { St(-60, 0, 0, 0, 40, 40), St(-12, 0, -12, -40) }),
                ("21_T_u_tjemenu_krivine", new[] { St(-60, 0, 0, 0, 40, 40), St(0, 0, 10, -45) }),
                ("22_dva_T_blizu", new[] { St(-60, 0, 60, 0), St(-7, 0, -7, 45), St(7, 0, 7, -45) }),
                ("23_dva_T_ista_strana_blizu", new[] { St(-60, 0, 60, 0), St(-8, 0, -8, 45), St(8, 0, 8, 45) }),
                ("24_paralelne_i_spojna", new[] { St(-60, 0, 60, 0), St(-60, 16, 60, 16), St(0, 0, 0, 16) }),
                ("25_paralelne_trotoari_se_dodiruju", new[] { St(-60, 0, 60, 0), St(-60, 9.5, 60, 9.5) }),
                ("26_kruzni_tok_4_kraka", new[] { Ring(17, N("sidewalkRight", 2)), St(20, 0, 60, 0), St(-20, 0, -60, 0), St(0, 20, 0, 60), St(0, -20, 0, -60) }),
                ("27_kruzni_tok_koso", new[] { Ring(17, N("sidewalkRight", 2)), St(20 * c30, 20 * s30, 60 * c30, 60 * s30), St(-20, 0, -60, 0), St(bike, 0, -20, 0, -60) }),
                ("28_zvijezda_5", Enumerable.Range(0, 5).Select(i => St(0, 0, 50 * Math.Cos(i * 2 * Math.PI / 5), 50 * Math.Sin(i * 2 * Math.PI / 5))).ToArray()),
                ("29_blok_zatvoren_i_prolaz", new[] { St(-40, -30, 40, -30, 40, 30, -40, 30, -40, -30), St(0, -30, 0, 30), St(40, 0, 90, 0) }),
                ("30_pristupna_cesta_T", new[] { St(-60, 0, 60, 0), S("road.access_road", new[] { 0.0, 0, 0, 40 }), S("road.driveway", new[] { 25.0, 0, 25, -30 }) }),
                ("31_kratki_krak", new[] { St(-60, 0, 60, 0), St(0, 0, 0, 9) }),
                ("32_jednosmjerna_u_dvosmjernu", new[] { St(-60, 0, 60, 0), St(P(("direction", ParamValue.Of("one_way"))), 0, 0, 0, 50) }),
                ("33_razdjelni_pojas", new[] { St(P(N("median", 2)), -60, 0, 60, 0), St(0, 0, 0, 50) }),
                ("34_veliki_radijus", new[] { St(P(N("cornerRadius", 12)), -60, 0, 60, 0), St(P(N("cornerRadius", 12)), 0, -50, 0, 50) }),
                ("35_razliciti_radijusi", new[] { St(P(N("cornerRadius", 3)), -60, 0, 60, 0), St(P(N("cornerRadius", 10)), 0, 0, 0, 50) }),
                ("36_S_krivina_i_raskrsnica", new[] { St(-80, 0, -30, 0, 0, 25, 40, 25, 70, 0, 110, 0), St(20, -40, 20, 60) }),
                ("37_ostar_zavoj", new[] { St(-60, 0, 0, 0, -40, 25) }),
                ("38_T_na_kraju_ulice", new[] { St(-60, 0, 0, 0), St(0, -40, 0, 40) }),
                ("39_kraj_blizu_ali_ne_dodiruje", new[] { St(-60, 0, 60, 0), St(0, 8, 0, 50) }),
                ("41_rampa_okomito_na_ulicu", new[] { St(-40, 0, 40, 0), R(new[] { 0.0, -4.85, 0, -24 }, null, "straight", true, 3.0, 0.25, false, 0, -3) }),
                ("42_rampa_koso_staza", new[] { St(bike, -40, 0, 40, 0), R(new[] { -5.0, 3, 5, 22 }, null, "straight", false, 3.0, 0.25, false, 0, -3), R(new[] { 22.0, 14, 22, 5.5 }, null, "straight", false, 3.0, 0.25, false, -3, 0) }),
                ("40_cetiri_kraka_iz_tacke", new[] { St(0, 0, 50, 0), St(0, 0, -50, 0), St(0, 0, 0, 50), St(0, 0, 0, -50) }),
                ("43_prijelaz_trotoar_160", new[] { St(-30, 0, 30, 0), Z(-2, 2, 3, false) }),
                ("44_prijelaz_staza_obilazi_rampu", new[] { St(P(N("bikeLeft", 1.5), N("bikeRight", 1.5), N("sidewalkLeft", 2.4), N("sidewalkRight", 1.6)), -30, 0, 30, 0), Z(-2, 2, 3, false) }),
                ("45_prijelaz_s_biciklistickom_stazom", new[] { St(bike, -30, 0, 30, 0), Z(-2, 2, 3, true) }),
                ("46_prijelaz_uzak_trotoar_staza_ne_obilazi", new[] { St(P(N("bikeLeft", 1.5), N("bikeRight", 1.5), N("sidewalkLeft", 1.2), N("sidewalkRight", 1.2)), -30, 0, 30, 0), Z(-2, 2, 3, true) }),
                ("48_krak_kruznog_trake_se_spajaju", new[] { Ring(17, N("sidewalkRight", 2)), St(P(N("median", 1.5), N("medianTo", 9), N("medianTaper", 7)), 19.5, 0, 70, 0), St(P(N("median", 1.5), N("medianTo", 9), N("medianTaper", 7)), -19.5, 0, -70, 0) }),
                ("49_rampa_koso_45_staza", new[] { St(bike, -40, 0, 40, 0), R(new[] { 0.0, 5.0, 14, 19 }, null, "straight", false, 3.0, 0.25, false, 0, -3) }),
                ("50_rampa_koso_30_staza", new[] { St(bike, -40, 0, 40, 0), R(new[] { 0.0, 5.0, 17.3, 15 }, null, "straight", true, 3.0, 0.25, false, 0, -3) }),
                ("47_rampa_spoj_radijus", new[] { St(-40, 0, 40, 0), R(new[] { -15.0, -4.85, -15, -24 }, null, "straight", true, 3.0, 0.25, false, 0, -3), R(new[] { 15.0, -4.85, 15, -24 }, null, "straight", true, 3.0, 0.25, false, 0, -3) }),
            };
            return list.Select(x => new object[] { x.Item1, x.Item2 });
        }

        /// <summary>
        /// Every combination that matters, generated: junctions at all angles, every street option, curves, garage ramps
        /// at all angles on both sides (in and beyond the sidewalk), roundabouts and pedestrian crossings.
        /// </summary>
        public static IEnumerable<object[]> Matrix()
        {
            var bike = P(N("bikeLeft", 1.5), N("bikeRight", 1.5));
            var list = new List<(string, SiteElement[])>();
            (double, double) Dir(double deg) => (Math.Cos(deg * Math.PI / 180), Math.Sin(deg * Math.PI / 180));

            // T and X junctions at every angle, without and with bike lanes
            foreach (int a in new[] { 20, 30, 45, 60, 75, 90, 105, 120, 135, 150, 160 })
            {
                (double c, double s) = Dir(a);
                list.Add(("M_T" + a, new[] { St(-70, 0, 70, 0), St(0, 0, 50 * c, 50 * s) }));
                list.Add(("M_T" + a + "_staze", new[] { St(bike, -70, 0, 70, 0), St(bike, 0, 0, 50 * c, 50 * s) }));
            }

            foreach (int a in new[] { 30, 45, 60, 90 })
            {
                (double c, double s) = Dir(a);
                list.Add(("M_X" + a, new[] { St(-70, 0, 70, 0), St(-50 * c, -50 * s, 50 * c, 50 * s) }));
                list.Add(("M_X" + a + "_staze", new[] { St(bike, -70, 0, 70, 0), St(bike, -50 * c, -50 * s, 50 * c, 50 * s) }));
            }

            // every street option on a T
            var options = new List<(string, (string, ParamValue)[])>
            {
                ("trake_2", P(N("lanesLeft", 2), N("lanesRight", 2))),
                ("trake_3", P(N("lanesLeft", 3), N("lanesRight", 3))),
                ("jednosmjerna_2", P(("direction", ParamValue.Of("one_way")), N("lanesRight", 2))),
                ("razdjelni_2", P(N("median", 2))),
                ("bez_trotoara", P(N("sidewalkLeft", 0), N("sidewalkRight", 0))),
                ("trotoar_3", P(N("sidewalkLeft", 3), N("sidewalkRight", 3))),
                ("staza_lijevo", P(N("bikeLeft", 1.5))),
                ("staza_bez_trotoara", P(N("bikeLeft", 1.5), N("bikeRight", 1.5), N("sidewalkLeft", 0), N("sidewalkRight", 0))),
                ("traka_2_75", P(N("laneWidth", 2.75))),
                ("traka_3_5", P(N("laneWidth", 3.5))),
                ("radijus_1", P(N("cornerRadius", 1))),
                ("radijus_15", P(N("cornerRadius", 15))),
            };
            foreach ((string n, (string, ParamValue)[] p) in options)
            {
                list.Add(("M_opcija_" + n, new[] { St(p, -70, 0, 70, 0), St(p, 0, 0, 0, 50) }));
            }

            // curves (axis every 10 degrees) and a T on the curve
            foreach (int r in new[] { 20, 50 })
            {
                var arc = new List<double>();
                for (int k = 0; k <= 9; k++)
                {
                    arc.Add(r * Math.Sin(k * 10 * Math.PI / 180));
                    arc.Add(r - (r * Math.Cos(k * 10 * Math.PI / 180)));
                }

                list.Add(("M_krivina_R" + r, new[] { St(arc.ToArray()) }));
                list.Add(("M_krivina_R" + r + "_T", new[] { St(bike, arc.ToArray()), St(r * Math.Sin(Math.PI / 4), r - (r * Math.Cos(Math.PI / 4)), r * Math.Sin(Math.PI / 4) + 30, r - (r * Math.Cos(Math.PI / 4)) - 30) }));
            }

            // garage ramps at every angle, on both sides, starting in the sidewalk or just beyond it, with and without bike lanes
            foreach (int a in new[] { 30, 45, 60, 90, 120, 135, 150 })
            {
                (double c, double s) = Dir(a);
                foreach (int side in new[] { 1, -1 })
                {
                    foreach (double y0 in new[] { 5.0, 7.5 })
                    {
                        string n = "M_rampa_" + a + (side > 0 ? "_lijevo" : "_desno") + (y0 < 6 ? "_u_trotoaru" : "_iza");
                        list.Add((n + "_staze", new[] { St(bike, -50, 0, 50, 0), R(new[] { 0.0, side * y0, 16 * c, side * (y0 + (16 * s)) }, null, "straight", true, 3.0, 0.25, false, 0, -3) }));
                        if (a == 45 || a == 90)
                        {
                            list.Add((n, new[] { St(-50, 0, 50, 0), R(new[] { 0.0, side * y0, 16 * c, side * (y0 + (16 * s)) }, null, "straight", false, 3.0, 0.25, false, 0, -3) }));
                        }
                    }
                }
            }

            // a ramp that ends at the road (driving up), a ramp next to a junction, two ramps side by side
            list.Add(("M_rampa_izlaz_gore", new[] { St(bike, -50, 0, 50, 0), R(new[] { 12.0, -22, 0, -6 }, null, "straight", true, 3.0, 0.25, false, -3, 0) }));
            list.Add(("M_rampa_uz_raskrsnicu", new[] { St(bike, -50, 0, 50, 0), St(bike, 0, 0, 0, -45), R(new[] { 11.0, -6.5, 11, -24 }, null, "straight", true, 3.0, 0.25, false, 0, -3) }));
            // parking along the street (bays skip the junction, the crossing and the driveway), trees and lights on the sidewalks
            var park = P(("parkingLeft", ParamValue.Of("parallel")), ("parkingRight", ParamValue.Of("parallel")), N("sidewalkLeft", 3), N("sidewalkRight", 3),
                ("treesLeft", ParamValue.Of(true)), ("treesRight", ParamValue.Of(true)), ("lightsLeft", ParamValue.Of(true)), ("lightsRight", ParamValue.Of(true)));
            list.Add(("M_parking_paralelno", new[] { St(park, -60, 0, 60, 0), St(0, 0, 0, -45), Z(-35, -32, 5, false) }));
            list.Add(("M_parking_okomito_rampa", new[] { St(P(("parkingRight", ParamValue.Of("perpendicular"))), -50, 0, 50, 0), R(new[] { 10.0, -11, 10, -28 }, null, "straight", false, 3.0, 0.25, false, 0, -3) }));
            list.Add(("M_dvije_rampe_blizu", new[] { St(bike, -50, 0, 50, 0), R(new[] { -4.0, -6.5, -4, -24 }, null, "straight", false, 3.0, 0.25, false, 0, -3), R(new[] { 4.0, -6.5, 4, -24 }, null, "straight", false, 3.0, 0.25, false, 0, -3) }));

            // roundabouts with 3 and 5 arms and bike lanes
            foreach (int arms in new[] { 3, 5 })
            {
                var e = new List<SiteElement> { Ring(17, N("sidewalkRight", 2)) };
                for (int k = 0; k < arms; k++)
                {
                    (double c, double s) = Dir((360.0 / arms * k) + 10);
                    e.Add(St(bike, 20 * c, 20 * s, 60 * c, 60 * s));
                }

                list.Add(("M_kruzni_" + arms + "_kraka", e.ToArray()));
            }

            // pedestrian crossings on a junction arm and on a street with bike lanes
            list.Add(("M_prijelaz_na_kraku", new[] { St(-50, 0, 50, 0), St(0, 0, 0, 50), Z(-20, -17, 3, false) }));
            list.Add(("M_prijelaz_staze", new[] { St(bike, -50, 0, 50, 0), Z(10, 13, 3, true), Z(-13, -10, 3, false) }));

            // bike lanes on one side only, ending at the junction corners (they narrow out over a few metres)
            list.Add(("M_staza_samo_sporedna", new[] { St(-50, 0, 50, 0), St(bike, 0, 0, 0, 50) }));
            list.Add(("M_staza_glavna_desno", new[] { St(P(N("bikeRight", 1.5)), -50, 0, 50, 0), St(0, 0, 0, -50) }));
            list.Add(("M_staza_jedna_strana_X", new[] { St(P(N("bikeLeft", 1.5)), -50, 0, 50, 0), St(P(N("bikeLeft", 1.5)), 0, -50, 0, 50) }));
            list.Add(("M_staza_koso_60", new[] { St(-50, 0, 50, 0), St(bike, 0, 0, 25, 43.3) }));

            // the same drawn far from the origin (state coordinates): nothing may depend on where the drawing lies
            double gx = 6500000, gy = 4850000;
            list.Add(("M_drzavne_koordinate", new[]
            {
                St(bike, gx - 50, gy, gx + 50, gy), St(bike, gx, gy, gx, gy + 50),
                R(new[] { gx + 20, gy - 5.0, gx + 20 + (16 * Math.Cos(Math.PI / 4)), gy - 5 - (16 * Math.Sin(Math.PI / 4)) }, null, "straight", true, 3.0, 0.25, false, 0, -3),
            }));

            // odd drawing: a very short street, a street with a doubled point, nearly straight bends
            list.Add(("M_kratka_ulica", new[] { St(-50, 0, 50, 0), St(0, 0, 0, 6) }));
            list.Add(("M_dupla_tacka", new[] { St(-50, 0, 0, 0, 0, 0, 50, 0) }));
            list.Add(("M_skoro_ravno", new[] { St(-50, 0, 0, 0.05, 50, 0) }));
            return list.Select(x => new object[] { x.Item1, x.Item2 });
        }

        [Theory]
        [MemberData(nameof(Matrix))]
        public void MatrixScenario(string name, SiteElement[] elements) => Scenario(name, elements);

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void Scenario(string name, SiteElement[] elements)
        {
            var raw = new Dictionary<RoadLevel, List<List<Vec2>>>();
            RoadNetwork.RawBand = (l, p) => raw[l] = p;
            RoadNetworkResult res = RoadElements.Network(elements, Cat)!;
            RoadNetwork.RawBand = null;
            Assert.NotNull(res);
            var issues = new List<string>();
            foreach (RoadLevel level in res.Bands.Keys)
            {
                foreach (RoadRegion r in res.Bands[level])
                {
                    if (r.Area < 0.3)
                    {
                        issues.Add("sliver " + level + " " + r.Area.ToString("0.###", CultureInfo.InvariantCulture) + " m2 at " + Fmt(r.Outer.Points[0]));
                    }
                }
            }

            // the rules every network keeps (marked red on the drawing)
            List<string> broken = RoadInvariants.Check(elements, res, Cat);
            string? dir = Environment.GetEnvironmentVariable("SDP_ROAD_RENDER");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, name + ".svg"), Svg(name, elements, res, issues, broken));
                if (issues.Count > 0)
                {
                    File.AppendAllText(Path.Combine(dir, "problemi.txt"), name + ": " + string.Join("; ", issues) + "\n");
                }

                if (broken.Count > 0)
                {
                    File.AppendAllText(Path.Combine(dir, "pravila.txt"), name + ": " + string.Join("; ", broken) + "\n");

                    // the raw outlines (before the arcs are fitted) near each place, to see where it comes from
                    var sbr = new StringBuilder();
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(string.Join(" ", broken), @"\((-?[0-9.]+); (-?[0-9.]+)\)"))
                    {
                        var at = new Vec2(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
                        sbr.Append("@ ").Append(Fmt(at)).Append('\n');
                        foreach (KeyValuePair<RoadLevel, List<List<Vec2>>> kv in raw)
                        {
                            foreach (List<Vec2> path in kv.Value)
                            {
                                List<int> near = Enumerable.Range(0, path.Count).Where(i => path[i].DistanceTo(at) < 6).ToList();
                                if (near.Count == 0)
                                {
                                    continue;
                                }

                                int i0 = Math.Max(0, near.Min() - 2), i1 = Math.Min(path.Count - 1, near.Max() + 2);
                                sbr.Append("  ").Append(kv.Key).Append(": ").Append(string.Join(" ", Enumerable.Range(i0, i1 - i0 + 1).Select(i => "(" + path[i].X.ToString("0.####", CultureInfo.InvariantCulture) + "," + path[i].Y.ToString("0.####", CultureInfo.InvariantCulture) + ")"))).Append('\n');
                            }
                        }
                    }

                    File.AppendAllText(Path.Combine(dir, "pravila_" + name + ".txt"), sbr.ToString());
                }
            }

            Assert.True(RulesReportOnly || broken.Count == 0, name + ": " + string.Join("; ", broken));
        }

        /// <summary>True only while new rules are being brought in: they are then reported (pravila.txt), not failed.</summary>
        private const bool RulesReportOnly = false;

        /// <summary>A pedestrian crossing across a street along the X axis (its stripes from x0 to x1), with or without a cycle strip.</summary>
        private static SiteElement Z(double x0, double x1, double half, bool bikeStrip)
        {
            var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.CrossingType, new PolygonGeometry(new Ring(new List<Vec3>
            {
                new Vec3(x0, -half, 0), new Vec3(x1, -half, 0), new Vec3(x1, half, 0), new Vec3(x0, half, 0),
            })))
            {
                Parameters = Cat.RequireType(RoadElements.CrossingType).CreateDefaultParameters(),
                Label = "PC",
            };
            e.Parameters["bikeLane"] = ParamValue.Of(bikeStrip);
            return e;
        }

        private static SiteElement WithP(SiteElement e, params (string Key, ParamValue Value)[] values)
        {
            foreach ((string key, ParamValue value) in values)
            {
                e.Parameters[key] = value;
            }

            return e;
        }

        private static SiteElement R(double[] xy, double[]? bulges, string kind, bool twoWay, double lane, double margin, bool island, double h0, double h1, double transition = 0)
        {
            var pts = new List<Vec3>();
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                pts.Add(new Vec3(xy[i], xy[i + 1], 0));
            }

            var e = new SiteElement(Guid.NewGuid().ToString(), GarageRamp.Type, new PathGeometry(bulges == null ? new Ring(pts) : new Ring(pts, bulges), false))
            {
                Parameters = Cat.RequireType(GarageRamp.Type).CreateDefaultParameters(),
                Label = "GR",
            };
            e.Parameters["kind"] = ParamValue.Of(kind);
            e.Parameters["direction"] = ParamValue.Of(twoWay ? "two_way" : "one_way");
            e.Parameters["laneWidth"] = ParamValue.Of(lane);
            e.Parameters["margin"] = ParamValue.Of(margin);
            e.Parameters["island"] = ParamValue.Of(island);
            e.Parameters["transition"] = ParamValue.Of(transition);
            e.Parameters["startLevel"] = ParamValue.Of(h0);
            e.Parameters["endLevel"] = ParamValue.Of(h1);
            return e;
        }

        [Fact]
        public void Preview_ShowsTheJunctionWithARoadAlreadyThere()
        {
            List<RoadSpec> present = RoadElements.Specs(new[] { St(-60, 0, 60, 0), St(-60, 200, 60, 200) }, Cat);
            var axis = new List<Vec2> { new Vec2(0, -50), new Vec2(0, 50) };

            // alone: no corners; with the roads of the drawing: the four corners of the crossroads, the far road left out
            Assert.Empty(RoadElements.Preview(axis, new RoadSpec())!.Fillets);
            RoadNetworkResult res = RoadElements.Preview(axis, new RoadSpec(), present)!;
            Assert.Equal(4, res.Fillets.Count);
            Assert.Equal(2, res.Axes.Count);
        }

        [Fact]
        public void Preview_FromInsideARoadDrawnInCentimetres()
        {
            List<RoadSpec> present = RoadElements.Specs(new[] { St(0, 0, 8000, 0) }, Cat, 100);
            Assert.Single(present);
            Assert.InRange(present[0].Axis.Max(p => p.X), 79.9, 80.1);
            RoadNetworkResult res = RoadElements.Preview(new List<Vec2> { new Vec2(30, -4.5), new Vec2(34, 40) }, new RoadSpec(), present)!;
            Assert.Equal(2, res.Axes.Count);
            Assert.NotEmpty(res.Fillets);
        }

        public static IEnumerable<object[]> Ramps()
        {
            yield return new object[] { "R1_pravolinijska_dvosmjerna_ostrvo", R(new[] { 0.0, 0, 22, 0 }, null, "straight", true, 3.0, 0.25, true, 0, -3) };
            yield return new object[] { "R2_pravolinijska_jednosmjerna", R(new[] { 0.0, 0, 20, 0 }, null, "straight", false, 3.0, 0.25, false, 0, -3) };
            yield return new object[] { "R3_pravolinijska_kosa_nalijevo", R(new[] { 20.0, 10, 0, 0 }, null, "straight", true, 3.5, 0.25, true, -3, 0) };
            yield return new object[] { "R4_kratka_prestrma", R(new[] { 0.0, 0, 9, 0 }, null, "straight", false, 2.5, 0.25, false, 0, -2) };
            yield return new object[] { "R5_polukruzna_jednosmjerna", R(new[] { 8.0, 0, -8, 0 }, new[] { 1.0, 0 }, "semicircular", false, 4.0, 0.5, false, 0, -3) };
            yield return new object[] { "R6_polukruzna_dvosmjerna_desno", R(new[] { -11.0, 0, 11, 0 }, new[] { -1.0, 0 }, "semicircular", true, 3.5, 0.25, false, 0, -3.5) };
            yield return new object[] { "R7_spiralna_1_5_kruga", R(new[] { 9.0, 0, -9, 0, 9, 0, -9, 0 }, new[] { 1.0, 1, 1, 0 }, "spiral", false, 4.0, 0.5, false, 0, -9) };
            yield return new object[] { "R9_prijelazne_dionice", R(new[] { 0.0, 0, 24, 0 }, null, "straight", true, 3.0, 0.25, true, 0, -3, 4) };
            SiteElement With(SiteElement e, params (string Key, ParamValue Value)[] values)
            {
                foreach ((string key, ParamValue value) in values)
                {
                    e.Parameters[key] = value;
                }

                return e;
            }

            (List<Vec2> fp, List<double> fb) = GarageRamp.FilletPath(new[] { new Vec2(0, 0), new Vec2(18, 0), new Vec2(18, 20), new Vec2(40, 20) }, 8);
            double[] fxy = fp.SelectMany(q => new[] { q.X, q.Y }).ToArray();
            yield return new object[] { "RA_kombinovana_sve", With(R(fxy, fb.ToArray(), "combined", true, 3.5, 0.25, false, 0, -4.5, 4),
                N("flatLength", 5), N("ceilingFrom", 30), N("ceilingLevel", -0.6), ("heated", ParamValue.Of(true)), ("drain", ParamValue.Of("both"))) };
            yield return new object[] { "RB_ploca_preniska", With(R(new[] { 0.0, 0, 26, 0 }, null, "straight", false, 3.0, 0.25, false, 0, -3.2, 4), N("ceilingFrom", 9), N("ceilingLevel", -0.3)) };
            yield return new object[] { "R8_vertikalna_dvosmjerna", R(new[] { 0.0, 0, 0, -18 }, null, "straight", true, 2.5, 0, true, 0, -2.8) };
        }

        [Theory]
        [MemberData(nameof(Ramps))]
        public void Ramp(string name, SiteElement element)
        {
            GarageRamp r = GarageRamp.All(new[] { element })[0];
            List<RampShape> plan = r.Plan();
            Assert.Contains(plan, x => x.Role == "surface");
            Assert.Contains(plan, x => x.Role == "middle");
            Assert.Contains(plan, x => x.Role == "arrow");
            Assert.Contains(plan, x => x.Role == "text" && x.Text!.Contains("L="));
            Assert.NotEmpty(r.Triangles());
            (List<Vec3[]> white, List<Vec3[]> yellow) = r.Paint3();
            Assert.NotEmpty(white);
            Assert.Equal(r.Margin > 0.01, yellow.Count > 0);

            string? dir = Environment.GetEnvironmentVariable("SDP_ROAD_RENDER");
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            Directory.CreateDirectory(dir);
            (Vec2 ls, Vec2 le) = r.LevelPoints();
            File.WriteAllText(Path.Combine(dir, name + ".svg"), ShapesSvg(plan, name + "  " + string.Join("  ", r.Labels()), new[] { ls, le }));
            File.WriteAllText(Path.Combine(dir, "S" + name.Substring(1) + "_presjek.svg"), ShapesSvg(r.Section(), name, new Vec2[0]));

            // the profile adds up: the parts end at the heights of the two ends
            List<(double Station, double Height)> prof = r.Profile();
            Assert.InRange(prof[0].Height - (r.StartHeight ?? 0), -1e-6, 1e-6);
            Assert.InRange(prof[prof.Count - 1].Height - (r.EndHeight ?? 0), -1e-6, 1e-6);
        }

        private static string ShapesSvg(List<RampShape> plan, string title, Vec2[] marks)
        {
            var all = plan.SelectMany(x => x.Role == "text" ? new List<Vec2> { x.Position } : x.Points).ToList();
            double x0 = all.Min(p => p.X) - 4, x1 = all.Max(p => p.X) + 4, y0 = all.Min(p => p.Y) - 4, y1 = all.Max(p => p.Y) + 4;
            var sb = new StringBuilder();
            sb.Append("<svg xmlns='http://www.w3.org/2000/svg' viewBox='").Append(F(x0)).Append(' ').Append(F(-y1)).Append(' ').Append(F(x1 - x0)).Append(' ').Append(F(y1 - y0)).Append("'>");
            sb.Append("<rect x='").Append(F(x0)).Append("' y='").Append(F(-y1)).Append("' width='").Append(F(x1 - x0)).Append("' height='").Append(F(y1 - y0)).Append("' fill='#1d2530'/>");
            sb.Append("<g transform='scale(1,-1)'>");
            foreach (RampShape shape in plan.Where(x => x.Role != "text"))
            {
                string d = PathOf(new RoadLoop(shape.Points, shape.Bulges));
                if (!shape.Closed)
                {
                    d = d.Substring(0, d.LastIndexOf(shape.Bulges.Count > 0 && Math.Abs(shape.Bulges[shape.Bulges.Count - 1]) > 1e-9 ? 'A' : 'L'));
                }

                string fill = !shape.Fill ? "none" : shape.Role == "surface" ? "#a9a9a9" : shape.Role == "island" ? "#6e6e6e" : shape.Role == "drain" ? "#3c3c3c" : "#fff";
                string stroke = shape.Role == "margin" ? "#ffe000" : shape.Role == "heated" ? "#ff8c3c" : shape.Role == "warning" ? "#ff4040" : shape.Role == "ceiling" || shape.Role == "thin" ? "#aaa" : shape.Fill && shape.Role != "island" && shape.Role != "drain" ? "none" : "#fff";
                sb.Append("<path fill='").Append(fill).Append("' stroke='").Append(stroke).Append("' stroke-width='").Append(F(shape.Width > 0 ? shape.Width : 0.04)).Append(shape.Role == "heated" ? "' stroke-dasharray='0.3 0.3" : string.Empty).Append("' d='").Append(d).Append("'/>");
            }

            foreach (Vec2 m in marks)
            {
                sb.Append("<circle cx='").Append(F(m.X)).Append("' cy='").Append(F(m.Y)).Append("' r='0.3' fill='#ffe000'/>");
            }

            sb.Append("</g>");
            foreach (RampShape t in plan.Where(x => x.Role == "text"))
            {
                sb.Append("<text text-anchor='middle' dominant-baseline='central' font-family='sans-serif' font-size='").Append(F(t.Height * 1.3)).Append("' textLength='").Append(F(t.Length)).Append("' lengthAdjust='spacingAndGlyphs' fill='").Append(t.Warning ? "#ff4040" : "#fff")
                    .Append("' transform='translate(").Append(F(t.Position.X)).Append(' ').Append(F(-t.Position.Y)).Append(") rotate(").Append(F(-t.Rotation * 180 / Math.PI)).Append(")'>").Append(t.Text!.Replace("<", "&lt;").Replace(">", "&gt;")).Append("</text>");
            }

            sb.Append("<text x='").Append(F(x0 + 0.5)).Append("' y='").Append(F(-y1 + 1.2)).Append("' font-size='0.9' fill='#9cf' font-family='sans-serif'>").Append(title.Replace("<", "&lt;").Replace(">", "&gt;")).Append("</text>");
            return sb.Append("</svg>").ToString();
        }

        private static string Fmt(Vec2 p) => p.X.ToString("0.##", CultureInfo.InvariantCulture) + "," + p.Y.ToString("0.##", CultureInfo.InvariantCulture);

        private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static string PathOf(RoadLoop l)
        {
            var sb = new StringBuilder();
            int n = l.Points.Count;
            sb.Append("M").Append(F(l.Points[0].X)).Append(' ').Append(F(l.Points[0].Y));
            for (int i = 0; i < n; i++)
            {
                Vec2 a = l.Points[i], b = l.Points[(i + 1) % n];
                double bulge = i < l.Bulges.Count ? l.Bulges[i] : 0;
                if (Math.Abs(bulge) < 1e-9)
                {
                    sb.Append('L').Append(F(b.X)).Append(' ').Append(F(b.Y));
                }
                else
                {
                    double r = a.DistanceTo(b) / 2 * (1 + (bulge * bulge)) / (2 * Math.Abs(bulge));
                    sb.Append('A').Append(F(r)).Append(' ').Append(F(r)).Append(" 0 ").Append(Math.Abs(bulge) > 1 ? 1 : 0).Append(' ').Append(bulge > 0 ? 1 : 0).Append(' ').Append(F(b.X)).Append(' ').Append(F(b.Y));
                }
            }

            return sb.Append('Z').ToString();
        }

        private static string Svg(string name, SiteElement[] elements, RoadNetworkResult res, List<string> issues, List<string>? broken = null)
        {
            var all = res.Bands.Values.SelectMany(b => b).SelectMany(r => r.Outer.Points).ToList();
            double x0 = all.Min(p => p.X) - 3, x1 = all.Max(p => p.X) + 3, y0 = all.Min(p => p.Y) - 3, y1 = all.Max(p => p.Y) + 3;
            var colors = new Dictionary<RoadLevel, string>
            {
                [RoadLevel.Edge] = "#e8d9a0", [RoadLevel.Sidewalk] = "#5b6470", [RoadLevel.Bike] = "#8a1030", [RoadLevel.Kerb] = "#f2f2f2", [RoadLevel.Carriageway] = "#a9a9a9",
            };
            var sb = new StringBuilder();
            sb.Append("<svg xmlns='http://www.w3.org/2000/svg' viewBox='").Append(F(x0)).Append(' ').Append(F(-y1)).Append(' ').Append(F(x1 - x0)).Append(' ').Append(F(y1 - y0)).Append("'>");
            sb.Append("<rect x='").Append(F(x0)).Append("' y='").Append(F(-y1)).Append("' width='").Append(F(x1 - x0)).Append("' height='").Append(F(y1 - y0)).Append("' fill='#1d2530'/>");
            sb.Append("<g transform='scale(1,-1)'>");
            foreach (RoadLevel level in new[] { RoadLevel.Edge, RoadLevel.Sidewalk, RoadLevel.Bike, RoadLevel.Kerb, RoadLevel.Carriageway })
            {
                if (!res.Bands.TryGetValue(level, out List<RoadRegion>? regions))
                {
                    continue;
                }

                foreach (RoadRegion r in regions)
                {
                    sb.Append("<path fill-rule='evenodd' fill-opacity='0.8' stroke='#000' stroke-width='0.04' fill='").Append(colors[level]).Append("' d='").Append(PathOf(r.Outer));
                    foreach (RoadLoop h in r.Holes)
                    {
                        sb.Append(PathOf(h));
                    }

                    sb.Append("'/>");
                }
            }

            foreach (RoadMarking m in res.Markings)
            {
                sb.Append("<polyline fill='none' stroke='#fff' stroke-width='0.12'").Append(m.Centre ? string.Empty : " stroke-dasharray='3 3'").Append(" points='").Append(string.Join(" ", m.Points.Select(Fmt))).Append("'/>");
            }

            foreach (RoadArrow a in res.Arrows)
            {
                sb.Append("<polygon fill='#fff' points='").Append(string.Join(" ", a.Outline().Select(Fmt))).Append("'/>");
            }

            foreach (SiteElement e in elements.Where(x => x.TypeId == RoadElements.CrossingType && x.Geometry is PolygonGeometry))
            {
                List<Vec2> outer = ((PolygonGeometry)e.Geometry).Outer.Vertices.Select(v => v.XY).ToList();
                foreach (Vec2[] bar in RoadElements.StripeBars(outer, 0.5, 0.5))
                {
                    sb.Append("<polygon fill='#fff' points='").Append(string.Join(" ", bar.Select(Fmt))).Append("'/>");
                }
            }

            foreach (List<Vec2> strip in RoadElements.BikeStrips(elements))
            {
                sb.Append("<polygon fill='#004f7c' fill-opacity='0.7' points='").Append(string.Join(" ", strip.Select(Fmt))).Append("'/>");
            }

            foreach (RoadLoop ramp in res.Ramps)
            {
                sb.Append("<polygon fill='#4a90e2' points='").Append(string.Join(" ", ramp.Points.Select(Fmt))).Append("'/>");
            }

            foreach (RoadRegion r in res.BikeRamps)
            {
                sb.Append("<path fill-rule='evenodd' stroke='#000' stroke-width='0.04' fill='#4a0c18' d='").Append(PathOf(r.Outer)).Append("'/>");
            }

            foreach (RoadRegion r in res.WalkRamps)
            {
                sb.Append("<path fill-rule='evenodd' stroke='#000' stroke-width='0.02' fill='#4a90e2' d='").Append(PathOf(r.Outer)).Append("'/>");
            }

            foreach (RoadRegion r in res.KerbRamps.Concat(res.WalkKerbRamps))
            {
                sb.Append("<path fill-rule='evenodd' stroke='#000' stroke-width='0.02' fill='#bbbbbb' d='").Append(PathOf(r.Outer)).Append("'/>");
            }

            foreach (GarageRamp ramp in GarageRamp.All(elements))
            {
                RampShape surface = ramp.Plan().First(x => x.Role == "surface");
                sb.Append("<path fill='#c9b458' fill-opacity='0.6' stroke='#ffe000' stroke-width='0.06' d='").Append(PathOf(new RoadLoop(surface.Points, surface.Bulges))).Append("'/>");
            }

            foreach (SiteElement e in elements)
            {
                if (e.Geometry is PathGeometry pg)
                {
                    List<Vec3> t = GeometryMath.Tessellate(pg.Ring, pg.Closed, 0.01, 256).ToList();
                    sb.Append("<polyline fill='none' stroke='#ff4040' stroke-width='0.08' stroke-dasharray='0.6 0.6' points='").Append(string.Join(" ", t.Select(v => Fmt(v.XY)))).Append(pg.Closed ? " " + Fmt(t[0].XY) : string.Empty).Append("'/>");
                }
            }

            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(string.Join(" ", broken ?? new List<string>()), @"\((-?[0-9.]+); (-?[0-9.]+)\)"))
            {
                sb.Append("<circle fill='none' stroke='#ff2020' stroke-width='0.12' r='0.8' cx='").Append(m.Groups[1].Value).Append("' cy='").Append(m.Groups[2].Value).Append("'/>");
            }

            sb.Append("</g>");
            sb.Append("<text x='").Append(F(x0 + 1)).Append("' y='").Append(F(-y1 + 3)).Append("' font-size='2.2' fill='#fff' font-family='sans-serif'>").Append(name).Append(issues.Count > 0 ? " !! " + string.Join("; ", issues) : string.Empty).Append("</text>");
            return sb.Append("</svg>").ToString();
        }
    }
}
