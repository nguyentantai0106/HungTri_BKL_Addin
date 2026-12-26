using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace HungTri.BklAddin.Core
{
    public enum SourceToolMode
    {
        Htools = 0,
        NttTools = 1,
        LispNam = 2
    }

    public enum MepSystemType
    {
        HvacDuct = 0,
        RefAndCondensate = 1,
        ChillerPipe = 2,
        FireProtection = 3,
        CableTray = 4,
        Plumbing = 5,
        Custom = 6,
        Electrical = 7
    }

    public enum EntityShapeKind
    {
        Straight = 0,
        Elbow = 1,
        Reducer = 2,
        TeeOrCross = 3,
        CustomPolygon = 4,
        PipeLine = 5,
        BlockItem = 6,
        ShoeTap = 7,
        SupplyPlenumBox = 8,
        ReturnPlenumBox = 9,
        FlexDuct = 10,
        AirTerminal = 11,
        AirDamper = 12,
        Silencer = 13,
        FlexConnector = 14,
        EndCap = 15,
        HvacEquipment = 16,
        RefnetJoint = 17,
        CopperGasPipe = 18,
        CondensatePipe = 19,
        CondensatePump = 20,
        OilTrap = 21,
        ExhaustLouver = 22,
        FreshAirLouver = 23,
        ElectricalEquipment = 24,
        LightingFixture = 25,
        SwitchSocket = 26,
        CableTraySupport = 27,
        ConduitPipe = 28,
        ConduitFitting = 29,
        ElvDevice = 30
    }

    public enum MatchStatus
    {
        MatchedExact = 0,
        MatchedTextOnly = 1,
        Propagated = 2,
        SizeMismatch = 3,
        MissingText = 4,
        ManualEdited = 5,
        FromHtriBlock = 6,
        FromNttLibrary = 7
    }

    public class TakeoffConfig
    {
        public SourceToolMode ToolMode { get; set; }
        public MepSystemType SystemType { get; set; }
        public string SystemLabel { get; set; }
        public string MaterialName { get; set; }
        public string TargetLayer { get; set; }
        public string HtsPrefix { get; set; }
        public bool TurnOffSourceLayers { get; set; }
        public List<string> SelectedLayers { get; set; }
        public bool UseWindowSelection { get; set; }
        public Point3d WindowMin { get; set; }
        public Point3d WindowMax { get; set; }
        public double DefaultHeightMm { get; set; }
        public double WidthToleranceMm { get; set; }
        public double TextSearchRadiusMm { get; set; }
        public double WasteFactorPercent { get; set; }
        public double UnitScaleToMeter { get; set; }
        public bool EnablePropagation { get; set; }
        public bool IncludeBlocksOnLayer { get; set; }
        public bool IncludeHvacGrillesAndDampers { get; set; }
        public double InsulationThicknessMm { get; set; }
        public double TmcStickLengthM { get; set; }
        public bool IncludeTmcAccessories { get; set; }

        public TakeoffConfig()
        {
            ToolMode = SourceToolMode.NttTools;
            SystemType = MepSystemType.HvacDuct;
            SystemLabel = "HVAC";
            MaterialName = "Ống gió tôn mạ kẽm";
            TargetLayer = "HTS-HVAC-OG";
            HtsPrefix = "HTS";
            TurnOffSourceLayers = true;
            SelectedLayers = new List<string>();
            UseWindowSelection = false;
            DefaultHeightMm = 300.0;
            WidthToleranceMm = 15.0;
            TextSearchRadiusMm = 1800.0;
            WasteFactorPercent = 0.0;
            UnitScaleToMeter = 0.001;
            EnablePropagation = true;
            IncludeBlocksOnLayer = true;
            IncludeHvacGrillesAndDampers = true;
            InsulationThicknessMm = 0.0;
            TmcStickLengthM = 2.5;
            IncludeTmcAccessories = true;
        }
    }

    public class ParsedSizeInfo
    {
        public bool IsValid { get; set; }
        public bool IsRound { get; set; }
        public bool IsPipeNominal { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double DiameterMm { get; set; }
        public double SecondaryWidthMm { get; set; }
        public double SecondaryHeightMm { get; set; }
        public string NormalizedSpec { get; set; }
        public string RawText { get; set; }
    }

    public class TextCandidate
    {
        public ObjectId ObjectId { get; set; }
        public string RawText { get; set; }
        public string CleanText { get; set; }
        public Point3d Position { get; set; }
        public double RotationRad { get; set; }
        public ParsedSizeInfo SizeInfo { get; set; }
    }

    public class TakeoffItem
    {
        public string Handle { get; set; }
        public ObjectId ObjectId { get; set; }
        public string SourceEntityType { get; set; }
        public string Layer { get; set; }
        public string SystemLabel { get; set; }
        public string MaterialName { get; set; }
        public EntityShapeKind ShapeKind { get; set; }
        public string SizeSpec { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double DiameterMm { get; set; }
        public bool IsRound { get; set; }
        public double GeomWidthMm { get; set; }
        public double GeomWidth2Mm { get; set; }
        public double GeomLengthMm { get; set; }
        public double MinZMm { get; set; }
        public double MaxZMm { get; set; }
        public double VerticalHeightM { get; set; }
        public double VerticalRiseMm
        {
            get { return Math.Max(0.0, MaxZMm - MinZMm); }
        }
        public bool IsVerticalRiser
        {
            get { return VerticalRiseMm > 150.0 || VerticalHeightM > 0.15; }
        }
        public string VerticalHeightText
        {
            get
            {
                return VerticalHeightM > 0.001
                    ? VerticalHeightM.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    : "0.00";
            }
        }
        public string ElevationText
        {
            get
            {
                bool useBop = (ShapeKind == EntityShapeKind.Straight ||
                               ShapeKind == EntityShapeKind.PipeLine ||
                               ShapeKind == EntityShapeKind.ConduitPipe ||
                               ShapeKind == EntityShapeKind.ConduitFitting ||
                               ShapeKind == EntityShapeKind.CopperGasPipe ||
                               ShapeKind == EntityShapeKind.CondensatePipe ||
                               ShapeKind == EntityShapeKind.Elbow ||
                               ShapeKind == EntityShapeKind.TeeOrCross ||
                               ShapeKind == EntityShapeKind.Reducer ||
                               ShapeKind == EntityShapeKind.CableTraySupport);
                string pfx = useBop ? "BOP" : "EL";

                if (VerticalRiseMm > 150.0)
                {
                    return string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "{0} {1:+0.00;-0.00;0.00}→{2:+0.00;-0.00;0.00}m",
                        pfx, MinZMm / 1000.0, MaxZMm / 1000.0);
                }
                double avgZ = (MinZMm + MaxZMm) * 0.5;
                if (Math.Abs(avgZ) > 10.0)
                {
                    return string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "{0} {1:+0.00;-0.00;0.00}m",
                        pfx, avgZ / 1000.0);
                }
                return "-";
            }
        }
        public double PlanAreaMm2 { get; set; }
        public double PlanPerimeterMm { get; set; }
        public int OpenEndsCount { get; set; }
        public double LengthM { get; set; }
        public double AreaM2 { get; set; }
        public double SheetThicknessMm { get; set; }
        public int Quantity { get; set; }
        public MatchStatus Status { get; set; }
        public string StatusNote { get; set; }
        public string MatchedText { get; set; }
        public Point3d CenterPoint { get; set; }
        public Point3d StartPoint { get; set; }
        public Point3d EndPoint { get; set; }
        public bool HasValidBounds { get; set; }
        public Point3d MinPoint { get; set; }
        public Point3d MaxPoint { get; set; }
        public double AngleRad { get; set; }
        public bool IsRectangle { get; set; }
        public double RectEdge1Mm { get; set; }
        public double RectEdge2Mm { get; set; }
        public double RectAngle1Rad { get; set; }
        public double RectAngle2Rad { get; set; }
        // Resolved RGB color of source CAD entity (including ByLayer lookup) for Supply/Return classification
        public int ColorR { get; set; }
        public int ColorG { get; set; }
        public int ColorB { get; set; }
        public int ColorAci { get; set; }
        // Inner detail lines / sub-polygons absorbed into this fitting (e.g. Shoe Tap internal fold lines)
        public List<ObjectId> ChildObjectIds { get; set; }

        public TakeoffItem()
        {
            Quantity = 1;
            SizeSpec = "";
            StatusNote = "";
            MatchedText = "";
            ChildObjectIds = new List<ObjectId>();
        }

        public string ShapeKindLabel
        {
            get { return SystemPresets.GetShapeKindLabel(ShapeKind); }
        }

        public string StatusLabel
        {
            get { return SystemPresets.GetMatchStatusLabel(Status); }
        }

        public bool IsWarning
        {
            get { return Status == MatchStatus.MissingText || Status == MatchStatus.SizeMismatch; }
        }
    }

    public class TakeoffSummaryRow
    {
        public string SystemLabel { get; set; }
        public string MaterialName { get; set; }
        public string ShapeKindLabel { get; set; }
        public string SizeSpec { get; set; }
        public double SheetThicknessMm { get; set; }
        public int Count { get; set; }
        public double TotalLengthM { get; set; }
        public double TotalAreaM2 { get; set; }
        public double TotalLengthWithWasteM { get; set; }
        public double TotalAreaWithWasteM2 { get; set; }
        public string PrimaryUnit { get; set; }
        public string FormulaDetail { get; set; }
    }

    public class TakeoffResult
    {
        public List<TakeoffItem> Items { get; set; }
        public List<TakeoffSummaryRow> Summary { get; set; }
        public int WarningCount { get; set; }
        public double GrandTotalLengthM { get; set; }
        public double GrandTotalAreaM2 { get; set; }
        public string DrawingName { get; set; }
        public DateTime Timestamp { get; set; }

        public TakeoffResult()
        {
            Items = new List<TakeoffItem>();
            Summary = new List<TakeoffSummaryRow>();
            Timestamp = DateTime.Now;
        }
    }

    public class BasketEntry
    {
        public string EntryId { get; set; }
        public DateTime AddedAt { get; set; }
        public string DrawingName { get; set; }
        public string SystemLabel { get; set; }
        public string MaterialName { get; set; }
        public string SourceLayersText { get; set; }
        public double WasteFactorPercent { get; set; }
        public List<TakeoffSummaryRow> SummaryRows { get; set; }
        public List<TakeoffItem> Items { get; set; }

        public BasketEntry()
        {
            EntryId = Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
            AddedAt = DateTime.Now;
            SummaryRows = new List<TakeoffSummaryRow>();
            Items = new List<TakeoffItem>();
        }
    }

    public class ConversionReport
    {
        public int ConvertedCount { get; set; }
        public int SkippedCount { get; set; }
        public string TargetLayer { get; set; }
        public bool SourceLayersTurnedOff { get; set; }
        public string SummaryMessage { get; set; }
    }

    public static class SystemPresets
    {
        public static string GetToolModeLabel(SourceToolMode mode)
        {
            switch (mode)
            {
                case SourceToolMode.Htools: return "Htools";
                case SourceToolMode.NttTools: return "NTT Tools";
                case SourceToolMode.LispNam: return "Lips NAM";
                default: return "NTT Tools";
            }
        }

        public static string GetToolModeDescription(SourceToolMode mode)
        {
            switch (mode)
            {
                case SourceToolMode.Htools:
                    return "Chế độ Htools / HTSD: Bóc Block chuẩn HTS-..., HTRI_BKL, MLINE chuẩn DN/D & xuất chuẩn VCS.";
                case SourceToolMode.NttTools:
                    return "Chế độ NTT Tools: Đọc XData NTT (TMC vật liệu/màu/cao độ, Conduit VERT_DROP, HVAC Pipe VRV) & 2.378 block thư viện NTT.";
                case SourceToolMode.LispNam:
                    return "Chế độ Lips NAM: Bóc bản vẽ 2D MLINE / Polyline / Rectangle / Đa giác phụ kiện + bắt Text kích thước W×H / Ø / DN & lan truyền.";
                default:
                    return "";
            }
        }

        public static string GetSystemCode(MepSystemType type)
        {
            switch (type)
            {
                case MepSystemType.HvacDuct: return "HVAC";
                case MepSystemType.RefAndCondensate: return "GAS-NGUNG";
                case MepSystemType.ChillerPipe: return "CHILLER";
                case MepSystemType.FireProtection: return "PCCC";
                case MepSystemType.CableTray: return "TMC";
                case MepSystemType.Electrical: return "DIEN";
                case MepSystemType.Plumbing: return "CTN";
                default: return "KHAC";
            }
        }

        public static string GetSystemDisplayName(MepSystemType type)
        {
            switch (type)
            {
                case MepSystemType.HvacDuct: return "HVAC - Ống gió & Thông gió";
                case MepSystemType.RefAndCondensate: return "Gas & Ngưng - Ống đồng VRV/VRF & Nước ngưng";
                case MepSystemType.ChillerPipe: return "Chiller - Ống nước lạnh";
                case MepSystemType.FireProtection: return "PCCC - Chữa cháy & Hút khói";
                case MepSystemType.CableTray: return "Điện - Thang / Máng cáp & Ống luồn dây (NTT)";
                case MepSystemType.Electrical: return "Điện - Chiếu sáng, Tủ điện, Ổ cắm & ELV (NTT)";
                case MepSystemType.Plumbing: return "CTN - Cấp thoát nước";
                default: return "Khác - Hệ tùy chỉnh";
            }
        }

        public static string GetDefaultTargetLayer(MepSystemType type)
        {
            switch (type)
            {
                case MepSystemType.HvacDuct: return "HTS-HVAC-OG";
                case MepSystemType.RefAndCondensate: return "HTS-GAS-NGUNG";
                case MepSystemType.ChillerPipe: return "HTS-CHILLER-ONG";
                case MepSystemType.FireProtection: return "HTS-PCCC-ONG";
                case MepSystemType.CableTray: return "HTS-TMC-MANGCAP";
                case MepSystemType.Electrical: return "HTS-DIEN-TB";
                case MepSystemType.Plumbing: return "HTS-CTN-ONG";
                default: return "HTS-MEP-BKL";
            }
        }

        public static short GetDefaultTargetLayerColor(MepSystemType type)
        {
            switch (type)
            {
                case MepSystemType.HvacDuct: return 4;           // Cyan
                case MepSystemType.RefAndCondensate: return 30;  // Copper Orange
                case MepSystemType.ChillerPipe: return 5;        // Blue
                case MepSystemType.FireProtection: return 1;     // Red
                case MepSystemType.CableTray: return 3;          // Green
                case MepSystemType.Electrical: return 40;        // Amber / Gold
                case MepSystemType.Plumbing: return 6;           // Magenta
                default: return 2;                               // Yellow
            }
        }

        public static string[] GetMaterialPresets(MepSystemType type)
        {
            switch (type)
            {
                case MepSystemType.HvacDuct:
                    return new string[]
                    {
                        "Ống gió tôn mạ kẽm",
                        "Ống gió chống cháy EI60/EI90/EI120",
                        "Ống gió cấp lạnh (có bảo ôn)",
                        "Ống gió Inox 304",
                        "Ống gió tròn xoắn",
                        "Ống gió mềm bảo ôn"
                    };
                case MepSystemType.RefAndCondensate:
                    return new string[]
                    {
                        "Ống gas đồng bọc cách nhiệt (VRV/VRF/Split)",
                        "Ống nước ngưng uPVC có bảo ôn",
                        "Hỗn hợp: Ống gas đồng + Nước ngưng",
                        "Ống đồng gas đơn (Đường lỏng / Đường hơi)"
                    };
                case MepSystemType.ChillerPipe:
                    return new string[]
                    {
                        "Ống thép đen Chiller (SCH40)",
                        "Ống thép đúc Chiller có bảo ôn",
                        "Ống giải nhiệt Cooling Tower",
                        "Ống nước ngưng uPVC có bảo ôn"
                    };
                case MepSystemType.FireProtection:
                    return new string[]
                    {
                        "Ống thép đen PCCC (Sprinkler)",
                        "Ống thép mạ kẽm PCCC (Vách tường)",
                        "Ống gió hút khói sự cố PCCC",
                        "Ống gió tăng áp cầu thang",
                        "Cáp / Ống luồn dây báo cháy"
                    };
                case MepSystemType.CableTray:
                    return new string[]
                    {
                        "Máng cáp sơn tĩnh điện (Cable Tray)",
                        "Thang cáp sơn tĩnh điện (Cable Ladder)",
                        "Máng cáp có nắp (Trunking)",
                        "Máng cáp mạ kẽm nhúng nóng",
                        "Máng lưới Inox (Wire Mesh Tray)",
                        "Ống nhựa cứng uPVC luồn dây điện (NTT)",
                        "Ống ruột gà PVC luồn dây điện (NTT)",
                        "Ống thép trơn EMT luồn dây điện (NTT)",
                        "Ống thép ren IMC luồn dây điện (NTT)",
                        "Ống ruột gà lõi thép FMC (NTT)",
                        "Cáp điện động lực & Chiếu sáng"
                    };
                case MepSystemType.Electrical:
                    return new string[]
                    {
                        "Thiết bị điện & Chiếu sáng (NTT)",
                        "Tủ điện & Thiết bị đóng cắt (NTT)",
                        "Công tắc, Ổ cắm & Điện nhẹ ELV (NTT)",
                        "Hệ thống chống sét & Tiếp địa (NTT)",
                        "Hệ thống điện mặt trời Solar (NTT)"
                    };
                case MepSystemType.Plumbing:
                    return new string[]
                    {
                        "Ống cấp nước PPR PN10/PN16",
                        "Ống thoát nước uPVC",
                        "Ống thoát nước mưa mái uPVC/HDPE",
                        "Ống cấp nước HDPE"
                    };
                default:
                    return new string[]
                    {
                        "Vật tư MEP tùy chỉnh",
                        "Cáp điện động lực",
                        "Ống luồn dây PVC/EMT"
                    };
            }
        }

        public static double GetDefaultHeightForSystem(MepSystemType type)
        {
            switch (type)
            {
                case MepSystemType.HvacDuct: return 300.0;
                case MepSystemType.CableTray: return 100.0;
                case MepSystemType.FireProtection: return 300.0;
                default: return 0.0;
            }
        }

        public static string GetShapeKindLabel(EntityShapeKind kind)
        {
            switch (kind)
            {
                case EntityShapeKind.Straight: return "Đoạn thẳng";
                case EntityShapeKind.Elbow: return "Cút / Co";
                case EntityShapeKind.Reducer: return "Côn thu";
                case EntityShapeKind.ShoeTap: return "Gót giày";
                case EntityShapeKind.SupplyPlenumBox: return "Box gió cấp";
                case EntityShapeKind.ReturnPlenumBox: return "Box gió hồi";
                case EntityShapeKind.FlexDuct: return "Ống gió mềm";
                case EntityShapeKind.AirTerminal: return "Miệng gió";
                case EntityShapeKind.AirDamper: return "Van gió";
                case EntityShapeKind.Silencer: return "Tiêu âm";
                case EntityShapeKind.FlexConnector: return "Khớp nối mềm";
                case EntityShapeKind.EndCap: return "Bịt đầu";
                case EntityShapeKind.HvacEquipment: return "Thiết bị HVAC";
                case EntityShapeKind.RefnetJoint: return "Bộ chia gas (Refnet)";
                case EntityShapeKind.CopperGasPipe: return "Ống gas đồng";
                case EntityShapeKind.CondensatePipe: return "Ống nước ngưng";
                case EntityShapeKind.CondensatePump: return "Bơm nước ngưng";
                case EntityShapeKind.OilTrap: return "Bẫy dầu";
                case EntityShapeKind.ExhaustLouver: return "Louver gió thải";
                case EntityShapeKind.FreshAirLouver: return "Louver gió tươi";
                case EntityShapeKind.ElectricalEquipment: return "Thiết bị điện";
                case EntityShapeKind.LightingFixture: return "Đèn chiếu sáng";
                case EntityShapeKind.SwitchSocket: return "Công tắc / Ổ cắm";
                case EntityShapeKind.CableTraySupport: return "Giá đỡ TMC";
                case EntityShapeKind.ConduitPipe: return "Ống luồn dây";
                case EntityShapeKind.ConduitFitting: return "Phụ kiện ống điện";
                case EntityShapeKind.ElvDevice: return "Thiết bị ELV";
                case EntityShapeKind.TeeOrCross: return "Tê / Chân rẽ / Chạc tư";
                case EntityShapeKind.CustomPolygon: return "Đa giác phụ kiện";
                case EntityShapeKind.PipeLine: return "Tuyến ống / Cáp";
                case EntityShapeKind.BlockItem: return "Thiết bị / Block";
                default: return "Khác";
            }
        }

        public static string GetMatchStatusLabel(MatchStatus status)
        {
            switch (status)
            {
                case MatchStatus.MatchedExact: return "OK (Khớp W)";
                case MatchStatus.MatchedTextOnly: return "OK (Theo Text)";
                case MatchStatus.Propagated: return "Lan truyền";
                case MatchStatus.SizeMismatch: return "CẢNH BÁO: Lệch W";
                case MatchStatus.MissingText: return "CẢNH BÁO: Thiếu Text";
                case MatchStatus.ManualEdited: return "Đã sửa tay";
                case MatchStatus.FromHtriBlock: return "Block Hưng Trí";
                case MatchStatus.FromNttLibrary: return "Thư viện NTT";
                default: return "";
            }
        }

        /// <summary>
        /// Detect the MEP system a CAD layer belongs to (returns null if neutral/architectural/unknown).
        /// </summary>
        public static MepSystemType? DetectLayerSystem(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return null;
            string up = layerName.Trim().ToUpperInvariant();

            // 1. TMC & Ống luồn dây điện (Thang / Máng cáp + Conduit PVC/EMT/IMC/FMC) — check BEFORE general Electrical
            bool isTrayLayer = (up.Contains("CABLE_TRAY") || up.Contains("CABLETRAY") || up.Contains("CABL-TRAY") ||
                                up.Contains("_TRAY") || up.Contains("-TRAY") || up.Contains("TRAY_") ||
                                up.Contains("TRAY-") || up == "TRAY") &&
                               !up.Contains("DRAIN") && !up.Contains("NGUNG") && !up.Contains("CONDENSATE");
            if (up.Contains("TMC") || up.Contains("MANGCAP") || up.Contains("MANG_CAP") || up.Contains("MANG-CAP") ||
                up.Contains("THANGCAP") || up.Contains("THANG_CAP") || up.Contains("THANG-CAP") ||
                up.Contains("KHAYCAP") || up.Contains("KHAY_CAP") || up.Contains("KHAY-CAP") ||
                isTrayLayer ||
                up.Contains("TRUNKING") || up.Contains("LADDER") ||
                up.Contains("CONDUIT") || up.Contains("MEP_ELEC_FLEX") ||
                up.Contains("MEP_ELEC_STEEL") || up.Contains("ONG_DIEN"))
            {
                return MepSystemType.CableTray;
            }

            // 2. Gas & Nước ngưng (VRV/VRF) — check BEFORE general HVAC
            if (up.Contains("ONG_DONG") || up.Contains("ONGDONG") || up.Contains("BO_CHIA_GAS") ||
                up.Contains("BOCHIAGA") || up.Contains("REFNET") || up.Contains("NUOC_NGUNG") ||
                up.Contains("NUOCNGUNG") || up.Contains("CONDENSATE") ||
                up.Contains("VRV") || up.Contains("VRF") ||
                up.Contains("_GAS") || up.Contains("GAS_") || up.Contains("-GAS"))
            {
                return MepSystemType.RefAndCondensate;
            }

            // 3. Chiller
            if (up.Contains("CHILLER") || up.Contains("NUOC_LANH") || up.Contains("CHW") ||
                up.Contains("_CWS") || up.Contains("_CWR"))
            {
                return MepSystemType.ChillerPipe;
            }

            // 4. PCCC (Fire Protection)
            if (up.Contains("PCCC") || up.Contains("FIRE") || up.Contains("SPRINKLER") ||
                up.Contains("CHUA_CHAY") || up.Contains("HUT_KHOI") || up.Contains("TANG_AP") ||
                up.Contains("BAO_CHAY"))
            {
                return MepSystemType.FireProtection;
            }

            // 5. Electrical (Điện — Conduit, Lighting, Socket, Panel, ELV)
            if (up.Contains("ELEC") || up.Contains("DIEN") || up.Contains("CONDUIT") ||
                up.Contains("LIGHT") || up.Contains("CHIEU_SANG") || up.Contains("SOCKET") ||
                up.Contains("O_CAM") || up.Contains("ELV") || up.Contains("CAMERA") ||
                up.Contains("SOLAR") || up.Contains("TIEP_DIA") || up.Contains("CHONG_SET") ||
                up.Contains("TU_DIEN") || up.Contains("POWER") || up.Contains("MEP_ELEC"))
            {
                return MepSystemType.Electrical;
            }

            // 6. Plumbing (CTN — Cấp thoát nước)
            if (up.Contains("CTN") || up.Contains("PLUMB") || up.Contains("CAP_NUOC") ||
                up.Contains("THOAT_NUOC") || up.Contains("NUOC_CAP") || up.Contains("NUOC_THAI") ||
                up.Contains("NUOC_MUA") || up.Contains("SANIT") ||
                up.Contains("_PPR") || up.Contains("_HDPE") || up.Contains("_UPVC"))
            {
                return MepSystemType.Plumbing;
            }

            // 7. HVAC (Ống gió & Thông gió)
            if (up.Contains("HVAC") || up.Contains("DHKK") || up.Contains("ONG_GIO") ||
                up.Contains("ONGGIO") || up.Contains("ONG_CAP") || up.Contains("ONG_HOI") ||
                up.Contains("ONG_TUOI") || up.Contains("ONG_THAI") || up.Contains("MIENG_GIO") ||
                up.Contains("DUCT") || up.Contains("EXHAUST") || up.Contains("FRESH_AIR") ||
                up.Contains("SUPPLY_AIR") || up.Contains("RETURN_AIR") || up.Contains("VENT"))
            {
                return MepSystemType.HvacDuct;
            }

            return null;
        }

        /// <summary>
        /// Strict isolation check: returns false if layer clearly belongs to a DIFFERENT MEP system.
        /// Neutral/unnamed layers are allowed unless strictMatchOnly is true.
        /// </summary>
        public static bool IsNttLayer(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return false;
            string up = layerName.Trim().ToUpperInvariant();
            return up.StartsWith("MEP_ELEC_") || up.StartsWith("MEP_HVAC_") ||
                   up.StartsWith("MEP_CTN_") || up.StartsWith("MEP_PCCC_") ||
                   up.StartsWith("NTT_") || up.StartsWith("NTT-");
        }

        public static bool IsHtoolsLayer(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return false;
            string up = layerName.Trim().ToUpperInvariant();
            return up.StartsWith("HTS-") || up.StartsWith("HTS_") ||
                   up.StartsWith("HTC-") || up.StartsWith("HTC_") ||
                   up.Contains("HTOOLS");
        }

        public static bool IsLayerAllowedForToolMode(string layerName, SourceToolMode toolMode)
        {
            if (toolMode == SourceToolMode.Htools)
            {
                return !IsNttLayer(layerName);
            }
            if (toolMode == SourceToolMode.NttTools)
            {
                return !IsHtoolsLayer(layerName);
            }
            // LispNam: allow general 2D layers, exclude NTT-specific layers
            return !IsNttLayer(layerName);
        }

        public static bool IsAnnotationOrCenterlineLayer(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return false;
            string up = layerName.Trim().ToUpperInvariant();
            return up.EndsWith("_TAM") || up.EndsWith("_TIM") || up.Contains("DUONG_TIM") ||
                   up.Contains("CENTERLINE") || up.EndsWith("_CENTER") ||
                   up.EndsWith("_TEXT") || up.EndsWith("-ANNO") || up.EndsWith("_ANNO") ||
                   up.Contains("BANG_TINH");
        }

        public static bool IsLayerAllowedForSystem(string layerName, MepSystemType targetSys, bool strictMatchOnly = false)
        {
            if (IsAnnotationOrCenterlineLayer(layerName)) return false;
            if (targetSys == MepSystemType.Custom) return true;
            MepSystemType? detected = DetectLayerSystem(layerName);
            if (!detected.HasValue)
            {
                return !strictMatchOnly;
            }
            return detected.Value == targetSys;
        }

        /// <summary>
        /// Auto-find companion NTT fitting/support layers in the drawing when a main NTT pipe/conduit/tray layer is picked.
        /// </summary>
        public static List<string> GetCompanionNttLayers(string pickedLayer, IEnumerable<string> allDrawingLayers, MepSystemType targetSys)
        {
            List<string> companions = new List<string>();
            if (string.IsNullOrWhiteSpace(pickedLayer) || allDrawingLayers == null) return companions;

            HashSet<string> existing = new HashSet<string>(allDrawingLayers, StringComparer.OrdinalIgnoreCase);
            string up = pickedLayer.Trim().ToUpperInvariant();
            string[] candidates = null;

            if (up == "MEP_ELEC_CONDUIT" || up == "MEP_ELEC_FLEX" || up == "MEP_ELEC_CONDUIT_FIT")
            {
                candidates = new string[] { "MEP_ELEC_CONDUIT", "MEP_ELEC_CONDUIT_FIT", "MEP_ELEC_FLEX" };
            }
            else if (up == "MEP_ELEC_STEEL_CONDUIT" || up == "MEP_ELEC_STEEL_FMC" || up == "MEP_ELEC_STEEL_FITTING")
            {
                candidates = new string[] { "MEP_ELEC_STEEL_CONDUIT", "MEP_ELEC_STEEL_FITTING", "MEP_ELEC_STEEL_FMC" };
            }
            else if (up == "MEP_ELEC_TMC" || up == "MEP_ELEC_TMC_GIA_DO")
            {
                candidates = new string[] { "MEP_ELEC_TMC", "MEP_ELEC_TMC_GIA_DO" };
            }
            else if (up == "NTT_ELEC_TMC" || up == "NTT_ELEC_TMC_GIA_DO" ||
                     up.StartsWith("NTT_ELEC_TRAY_") || up.StartsWith("NTT_ELEC_TRUNKING_") ||
                     up.StartsWith("NTT_ELEC_LADDER_"))
            {
                candidates = new string[] { "NTT_ELEC_TMC_GIA_DO" };
            }
            else if (up == "MEP_HVAC_ONG_DONG_GAS" || up == "MEP_HVAC_ONG_DONG_LONG" || up == "MEP_HVAC_BO_CHIA_GAS")
            {
                candidates = new string[] { "MEP_HVAC_ONG_DONG_GAS", "MEP_HVAC_ONG_DONG_LONG", "MEP_HVAC_BO_CHIA_GAS" };
            }
            else if (up == "MEP_HVAC_ONG_GIO" || up == "MEP_HVAC_ONG_CAP" || up == "MEP_HVAC_ONG_HOI" ||
                     up == "MEP_HVAC_ONG_TUOI" || up == "MEP_HVAC_ONG_THAI")
            {
                candidates = new string[] { "MEP_HVAC_MIENG_GIO", "MEP_HVAC_THIET_BI" };
            }

            if (candidates != null)
            {
                foreach (string c in candidates)
                {
                    if (existing.Contains(c) && IsLayerAllowedForSystem(c, targetSys, false))
                    {
                        companions.Add(c);
                    }
                }
            }
            return companions;
        }
    }
}
