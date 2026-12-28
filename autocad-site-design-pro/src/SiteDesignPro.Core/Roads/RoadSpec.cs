using System;
using System.Collections.Generic;
using System.Globalization;
using SiteDesignPro.Core.Geometry;

namespace SiteDesignPro.Core.Roads
{
    /// <summary>
    /// One road of the network: its axis and cross-section (metres). Two-way roads have their axis between the two
    /// directions (lanes left of the axis drive against the axis direction, lanes right of it with it - right-hand
    /// traffic); one-way roads have the axis in the middle and all lanes drive along the axis direction.
    /// From the axis outwards on each side: carriageway, kerb (15 cm), bike lane, sidewalk, edge (10 cm).
    /// </summary>
    public sealed class RoadSpec
    {
        public const double KerbWidth = 0.15;
        public const double EdgeWidth = 0.10;
        public const double MaxSidewalk = 5.0;
        public const double MaxBike = 2.0;

        public string Id { get; set; } = string.Empty;

        /// <summary>Label shown in notes (element label such as U-001); the id when there is none.</summary>
        public string Name { get; set; } = string.Empty;

        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;

        /// <summary>Axis (centre line) points in metres; arcs already tessellated.</summary>
        public List<Vec2> Axis { get; set; } = new List<Vec2>();

        public bool Closed { get; set; }

        /// <summary>
        /// Axis vertices between two straight segments, which the network rounds (metres). Null: every vertex of the
        /// axis is such a corner (axes built in code); vertices of arcs drawn in the axis are left out.
        /// </summary>
        public List<Vec2>? Corners { get; set; }

        public bool OneWay { get; set; }

        /// <summary>Two-way: lanes left of the axis (against the axis direction). Ignored for one-way roads.</summary>
        public int LanesLeft { get; set; } = 1;

        /// <summary>Two-way: lanes right of the axis (with the axis direction). One-way: all lanes.</summary>
        public int LanesRight { get; set; } = 1;

        public double LaneWidth { get; set; } = 3.0;

        public double SidewalkLeft { get; set; } = 1.6;

        public double SidewalkRight { get; set; } = 1.6;

        public double BikeLeft { get; set; }

        public double BikeRight { get; set; }

        /// <summary>Parking along the carriageway on the left side (between the lanes and the kerb).</summary>
        public RoadParking ParkingLeft { get; set; }

        /// <summary>Parking along the carriageway on the right side.</summary>
        public RoadParking ParkingRight { get; set; }

        /// <summary>Parallel bays: 2,0 m wide, 6,0 m long (along the road).</summary>
        public const double ParallelDepth = 2.0;

        public const double ParallelLength = 6.0;

        /// <summary>Perpendicular bays: 5,0 m deep, 2,5 m wide (along the road).</summary>
        public const double PerpendicularDepth = 5.0;

        public const double PerpendicularLength = 2.5;

        /// <summary>Width the parking adds to the carriageway on one side.</summary>
        public double ParkingDepth(bool left)
        {
            RoadParking p = left ? ParkingLeft : ParkingRight;
            return p == RoadParking.Parallel ? ParallelDepth : p == RoadParking.Perpendicular ? PerpendicularDepth : 0;
        }

        /// <summary>A row of trees in the sidewalk on the left / right side.</summary>
        public bool TreesLeft { get; set; }

        public bool TreesRight { get; set; }

        /// <summary>Distance between the trees of a row (m).</summary>
        public double TreeSpacing { get; set; } = 10;

        /// <summary>Street lights along the sidewalk on the left / right side.</summary>
        public bool LightsLeft { get; set; }

        public bool LightsRight { get; set; }

        /// <summary>Distance between the street lights (m).</summary>
        public double LightSpacing { get; set; } = 25;

        /// <summary>
        /// Two-way roads: width of the median between the directions (splitter islands, hatched area); the lanes of
        /// each direction start at half of it from the axis. 0 = none.
        /// </summary>
        public double Median { get; set; }

        public const double MaxMedian = 6.0;

        /// <summary>
        /// Two-way roads with a median: distance along the axis from its start (as drawn) up to which the median is
        /// full; behind it the lanes of both directions come together over <see cref="MedianTaper"/> and the road
        /// continues without the median, the directions separated by one continuous line. 0 = median over the whole road.
        /// </summary>
        public double MedianTo { get; set; }

        /// <summary>Length over which the median narrows to nothing after <see cref="MedianTo"/>.</summary>
        public double MedianTaper { get; set; }

        /// <summary>True when the median ends along the road (roundabout arms).</summary>
        public bool MedianEnds => !OneWay && !Closed && Median > 0 && MedianTo > 0;

        /// <summary>Network use: station (along the final axis) where the median starts to narrow and where it is gone.</summary>
        internal double TaperFrom { get; set; } = double.PositiveInfinity;

        internal double TaperTo { get; set; } = double.PositiveInfinity;

        /// <summary>
        /// How much every offset from the axis is pulled towards it at a station (metres): 0 where the median is full,
        /// half the median where it is gone.
        /// </summary>
        public double Shrink(double station)
        {
            if (station <= TaperFrom || double.IsInfinity(TaperFrom))
            {
                return 0;
            }

            double hm = HalfMedian;
            return station >= TaperTo || TaperTo - TaperFrom < 1e-6 ? hm : hm * (station - TaperFrom) / (TaperTo - TaperFrom);
        }

        /// <summary>15 cm kerb at the road edge (simple roads without a cross-section have none).</summary>
        public bool Kerbs { get; set; } = true;

        /// <summary>Dashed lines between lanes and the centre line.</summary>
        public bool Markings { get; set; } = true;

        /// <summary>Direction arrows on the carriageway.</summary>
        public bool Arrows { get; set; } = true;

        public double ArrowSpacing { get; set; } = 40;

        /// <summary>Actual kerb radius at junctions (kerb line between road level and sidewalk).</summary>
        public double CornerRadius { get; set; } = DefaultCornerRadius;

        /// <summary>
        /// Radius of the vertical curves at the breaks of the road's profile (m, parameter verticalRadius); 0 keeps
        /// the profile straight between the elevation marks. A mark can have its own radius.
        /// </summary>
        public double VerticalRadius { get; set; }

        /// <summary>
        /// Kerb radius for residential streets (up to 40 km/h) used by passenger cars and small delivery trucks:
        /// small enough to keep pedestrians safe and crossings short, large enough for a small truck to turn.
        /// </summary>
        public const double DefaultCornerRadius = 6.0;

        public int TotalLanes => OneWay ? LanesRight : LanesLeft + LanesRight;

        public double CarriagewayLeft => OneWay ? TotalLanes * LaneWidth / 2 : (Median / 2) + (LanesLeft * LaneWidth);

        public double CarriagewayRight => OneWay ? TotalLanes * LaneWidth / 2 : (Median / 2) + (LanesRight * LaneWidth);

        /// <summary>Half the median of a two-way road (0 for one-way roads).</summary>
        public double HalfMedian => OneWay ? 0 : Median / 2;

        public double CarriagewayWidth => CarriagewayLeft + CarriagewayRight;

        /// <summary>
        /// Effective corner radius (carriageway edge). The 15 cm kerb stands at the carriageway edge, the bike lane is
        /// behind it at sidewalk level, so the effective radius is the actual kerb radius.
        /// </summary>
        public double EffectiveRadius => CornerRadius;

        /// <summary>
        /// Distance from the axis to the outer edge of a level on one side. From the axis outwards: carriageway, kerb
        /// 15 cm (at the carriageway edge), bike lane (at sidewalk level, no kerb between it and the sidewalk),
        /// sidewalk, edging 10 cm along the outer line.
        /// </summary>
        public double Extent(RoadLevel level, bool left)
        {
            // the parking lies at the level of the carriageway, beside the lanes: the asphalt is that much wider
            double c = (left ? CarriagewayLeft : CarriagewayRight) + ParkingDepth(left);
            double k = c + (Kerbs ? KerbWidth : 0);
            double bike = left ? BikeLeft : BikeRight;
            double b = k + bike;
            double sw = left ? SidewalkLeft : SidewalkRight;
            double s = b + sw;
            double e = s + (sw + bike > 0 ? EdgeWidth : 0);
            switch (level)
            {
                case RoadLevel.Carriageway: return c;
                case RoadLevel.Kerb: return k;
                case RoadLevel.Bike: return b;
                case RoadLevel.Sidewalk: return s;
                default: return e;
            }
        }

        /// <summary>Clamps the inputs to the supported ranges and returns what was changed.</summary>
        public List<string> Normalize()
        {
            var notes = new List<string>();
            int Clamp(int v, int lo, int hi, string what)
            {
                int r = Math.Max(lo, Math.Min(hi, v));
                if (r != v)
                {
                    notes.Add(what + " je ograničen na " + r + ".");
                }

                return r;
            }

            double ClampD(double v, double lo, double hi, string what)
            {
                if (!Compat.IsFinite(v))
                {
                    v = lo;
                }

                double r = Math.Max(lo, Math.Min(hi, v));
                if (Math.Abs(r - v) > 1e-9)
                {
                    notes.Add(what + " je ograničena na " + r.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',') + " m.");
                }

                return r;
            }

            LanesLeft = Clamp(LanesLeft, 1, 3, "Broj traka lijevo");
            LanesRight = Clamp(LanesRight, 1, 3, "Broj traka desno");
            LaneWidth = ClampD(LaneWidth, 2.5, 4.5, "Širina saobraćajne trake");
            SidewalkLeft = ClampD(SidewalkLeft, 0, MaxSidewalk, "Širina lijevog trotoara");
            SidewalkRight = ClampD(SidewalkRight, 0, MaxSidewalk, "Širina desnog trotoara");
            BikeLeft = ClampD(BikeLeft, 0, MaxBike, "Širina lijeve biciklističke staze");
            BikeRight = ClampD(BikeRight, 0, MaxBike, "Širina desne biciklističke staze");
            CornerRadius = ClampD(CornerRadius, 1, 30, "Radijus ivičnjaka");
            ArrowSpacing = ClampD(ArrowSpacing, 10, 200, "Razmak strelica");
            Median = ClampD(Median, 0, MaxMedian, "Širina srednjeg ostrva");
            TreeSpacing = ClampD(TreeSpacing, 5, 50, "Razmak stabala");
            LightSpacing = ClampD(LightSpacing, 10, 60, "Razmak rasvjetnih stubova");
            return notes;
        }

        public RoadSpec CloneParameters() => new RoadSpec
        {
            OneWay = OneWay,
            LanesLeft = LanesLeft,
            LanesRight = LanesRight,
            LaneWidth = LaneWidth,
            SidewalkLeft = SidewalkLeft,
            SidewalkRight = SidewalkRight,
            BikeLeft = BikeLeft,
            BikeRight = BikeRight,
            Arrows = Arrows,
            ArrowSpacing = ArrowSpacing,
            Kerbs = Kerbs,
            Markings = Markings,
            CornerRadius = CornerRadius,
            VerticalRadius = VerticalRadius,
            Median = Median,
            MedianTo = MedianTo,
            MedianTaper = MedianTaper,
            ParkingLeft = ParkingLeft,
            ParkingRight = ParkingRight,
            TreesLeft = TreesLeft,
            TreesRight = TreesRight,
            TreeSpacing = TreeSpacing,
            LightsLeft = LightsLeft,
            LightsRight = LightsRight,
            LightSpacing = LightSpacing,
        };

        /// <summary>Compact text form stored on the axis in the drawing ("key=value;..." with invariant numbers).</summary>
        public string ToParameterString()
        {
            string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            return "v=1;oneway=" + (OneWay ? 1 : 0) + ";ll=" + LanesLeft + ";lr=" + LanesRight + ";lw=" + N(LaneWidth) +
                   ";sl=" + N(SidewalkLeft) + ";sr=" + N(SidewalkRight) + ";bl=" + N(BikeLeft) + ";br=" + N(BikeRight) +
                   ";arrows=" + (Arrows ? 1 : 0) + ";as=" + N(ArrowSpacing) + ";r=" + N(CornerRadius) + ";med=" + N(Median) +
                   ";pl=" + (int)ParkingLeft + ";pr=" + (int)ParkingRight + ";tl=" + (TreesLeft ? 1 : 0) + ";tr=" + (TreesRight ? 1 : 0) +
                   ";ts=" + N(TreeSpacing) + ";ql=" + (LightsLeft ? 1 : 0) + ";qr=" + (LightsRight ? 1 : 0) + ";qs=" + N(LightSpacing);
        }

        public static RoadSpec FromParameterString(string text)
        {
            var s = new RoadSpec();
            foreach (string part in (text ?? string.Empty).Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = part.Substring(0, eq).Trim();
                string val = part.Substring(eq + 1).Trim();
                double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double d);
                switch (key)
                {
                    case "oneway": s.OneWay = d > 0.5; break;
                    case "ll": s.LanesLeft = (int)Math.Round(d); break;
                    case "lr": s.LanesRight = (int)Math.Round(d); break;
                    case "lw": s.LaneWidth = d; break;
                    case "sl": s.SidewalkLeft = d; break;
                    case "sr": s.SidewalkRight = d; break;
                    case "bl": s.BikeLeft = d; break;
                    case "br": s.BikeRight = d; break;
                    case "arrows": s.Arrows = d > 0.5; break;
                    case "as": s.ArrowSpacing = d; break;
                    case "r": s.CornerRadius = d; break;
                    case "med": s.Median = d; break;
                    case "pl": s.ParkingLeft = (RoadParking)Math.Max(0, Math.Min(2, (int)Math.Round(d))); break;
                    case "pr": s.ParkingRight = (RoadParking)Math.Max(0, Math.Min(2, (int)Math.Round(d))); break;
                    case "tl": s.TreesLeft = d > 0.5; break;
                    case "tr": s.TreesRight = d > 0.5; break;
                    case "ts": s.TreeSpacing = d; break;
                    case "ql": s.LightsLeft = d > 0.5; break;
                    case "qr": s.LightsRight = d > 0.5; break;
                    case "qs": s.LightSpacing = d; break;
                }
            }

            s.Normalize();
            return s;
        }
    }

    /// <summary>Parking along a side of the carriageway.</summary>
    public enum RoadParking
    {
        None = 0,
        Parallel = 1,
        Perpendicular = 2,
    }

    /// <summary>Levels of the cross-section from the axis outwards.</summary>
    public enum RoadLevel
    {
        Carriageway = 0,
        Bike = 1,
        Kerb = 2,
        Sidewalk = 3,
        Edge = 4,
    }
}
