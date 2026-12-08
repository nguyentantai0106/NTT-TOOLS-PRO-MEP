using System;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;

namespace TaiAiAddin.Models
{
    public enum DuctTeeStyle
    {
        PantsWye1 = 1,        // Chạc ba kiểu 1 (Tê quần 2 nhánh cong)
        RadiusBranchTee2 = 2, // Chạc ba kiểu 2 (Tê bo cong rẽ nhánh 90°)
        RoundLateralWye45 = 3 // Chạc ba ống gió tròn (Chạc Y 45°)
    }

    public enum DuctVerticalAlign
    {
        Center = 0,    // Đồng tâm cao độ H (mặc định)
        BottomBop = 1, // Canh bằng đáy (BOP)
        Top = 2        // Canh bằng đỉnh (TOP)
    }

    /// <summary>
    /// Tham số độc lập 3 cửa cho Bộ 3 Block Chạc ba ống gió (VTE).
    /// Lưu 2 chiều trong XData "NTT_HVAC_TEE" để chỉnh sửa trực tiếp Block đã đặt và dựng LOD 400 trên BIM 3D Studio.
    /// </summary>
    public class DuctTeeParams
    {
        public const string RegAppTeeName = "NTT_HVAC_TEE";

        public DuctTeeStyle Style { get; set; }
        public DuctSystemType SystemType { get; set; }

        // Cửa 1 (Đầu vào chính — đối với ống tròn dùng W1 = D1)
        public double W1 { get; set; }
        public double H1 { get; set; }

        // Cửa 2 (Nhánh phải của Kiểu 1 / Đầu thẳng ra của Kiểu 2 & Kiểu 3)
        public double W2 { get; set; }
        public double H2 { get; set; }

        // Cửa 3 (Nhánh trái của Kiểu 1 / Nhánh rẽ 90° của Kiểu 2 / Nhánh rẽ 45° của Kiểu 3)
        public double W3 { get; set; }
        public double H3 { get; set; }

        // Thông số hình học bo cong & cổ bích
        public double InnerRadius { get; set; }
        public double CollarLen { get; set; }
        public double MainLen { get; set; }
        public double BranchLen { get; set; }

        public DuctVerticalAlign VertAlign { get; set; }
        public bool FlipSide { get; set; }
        public double BopMm { get; set; }

        public DuctTeeParams()
        {
            Style = DuctTeeStyle.PantsWye1;
            SystemType = DuctSystemType.SA;
            W1 = 500.0;
            H1 = 250.0;
            W2 = 300.0;
            H2 = 250.0;
            W3 = 250.0;
            H3 = 200.0;
            InnerRadius = 150.0;
            CollarLen = 60.0;
            MainLen = 500.0;
            BranchLen = 250.0;
            VertAlign = DuctVerticalAlign.Center;
            FlipSide = false;
            BopMm = 2800.0;
        }

        public DuctTeeParams Clone()
        {
            return (DuctTeeParams)MemberwiseClone();
        }

        public void Normalize()
        {
            W1 = Math.Max(100.0, Math.Round(W1));
            H1 = Math.Max(100.0, Math.Round(H1));
            W2 = Math.Max(100.0, Math.Round(W2));
            H2 = Math.Max(100.0, Math.Round(H2));
            W3 = Math.Max(100.0, Math.Round(W3));
            H3 = Math.Max(100.0, Math.Round(H3));
            InnerRadius = Math.Max(80.0, Math.Round(InnerRadius));
            CollarLen = Math.Max(40.0, Math.Round(CollarLen));

            if (Style == DuctTeeStyle.RoundLateralWye45)
            {
                H1 = W1;
                if (W2 > W1) W2 = W1;
                H2 = W2;
                if (W3 > W1) W3 = W1;
                H3 = W3;
                double minMain = Math.Round(W1 * 0.4 + W3 * 1.42 + CollarLen * 2.0 + 120.0);
                if (MainLen < minMain) MainLen = minMain;
                double minBr = Math.Round(W1 * 0.5 + W3 * 0.5 + 100.0);
                if (BranchLen < minBr) BranchLen = minBr;
            }
            else
            {
                // Ràng buộc cao độ nhánh không vượt quá H1 ống chính
                if (H2 > H1) H2 = H1;
                if (H3 > H1) H3 = H1;
                if (Style == DuctTeeStyle.RadiusBranchTee2)
                {
                    double minMain = Math.Round(CollarLen + InnerRadius + W3 + CollarLen);
                    if (MainLen < minMain) MainLen = minMain;
                }
            }
        }

        public double GetBranchZOffset(double branchH)
        {
            if (Style == DuctTeeStyle.RoundLateralWye45)
                return 0.5 * (H1 - branchH);
            if (VertAlign == DuctVerticalAlign.BottomBop) return 0.0;
            if (VertAlign == DuctVerticalAlign.Top) return Math.Max(0.0, H1 - branchH);
            return Math.Max(0.0, 0.5 * (H1 - branchH));
        }

        public string Serialize()
        {
            Normalize();
            return string.Format(CultureInfo.InvariantCulture,
                "V1|{0}|{1:0}|{2:0}|{3:0}|{4:0}|{5:0}|{6:0}|{7:0}|{8:0}|{9:0}|{10:0}|{11}|{12}",
                (int)Style, W1, H1, W2, H2, W3, H3, InnerRadius, CollarLen, MainLen, BranchLen,
                (int)VertAlign, FlipSide ? 1 : 0);
        }

        public static DuctTeeParams Deserialize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string[] t = raw.Split('|');
            if (t.Length < 14 || t[0] != "V1") return null;

            DuctTeeParams p = new DuctTeeParams();
            int st;
            if (int.TryParse(t[1], out st) && st >= 1 && st <= 3) p.Style = (DuctTeeStyle)st;
            p.W1 = ParseD(t[2], 500.0);
            p.H1 = ParseD(t[3], 250.0);
            p.W2 = ParseD(t[4], 300.0);
            p.H2 = ParseD(t[5], 250.0);
            p.W3 = ParseD(t[6], 250.0);
            p.H3 = ParseD(t[7], 200.0);
            p.InnerRadius = ParseD(t[8], 150.0);
            p.CollarLen = ParseD(t[9], 60.0);
            p.MainLen = ParseD(t[10], 500.0);
            p.BranchLen = ParseD(t[11], 250.0);
            int al;
            if (int.TryParse(t[12], out al) && al >= 0 && al <= 2) p.VertAlign = (DuctVerticalAlign)al;
            p.FlipSide = (t[13] == "1");
            p.Normalize();
            return p;
        }

        private static double ParseD(string s, double fallback)
        {
            double v;
            return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        public static void AttachToEntity(Transaction tr, Database db, Entity ent, DuctTeeParams p)
        {
            if (tr == null || db == null || ent == null || p == null) return;
            RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(RegAppTeeName))
            {
                rat.UpgradeOpen();
                RegAppTableRecord rec = new RegAppTableRecord();
                rec.Name = RegAppTeeName;
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            using (ResultBuffer rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppTeeName),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, p.Serialize())))
            {
                ent.XData = rb;
            }
        }

        public static string ReadRawFromEntity(Entity ent)
        {
            if (ent == null) return null;
            ResultBuffer rb = ent.GetXDataForApplication(RegAppTeeName);
            if (rb == null) return null;
            try
            {
                TypedValue[] tvs = rb.AsArray();
                for (int i = 0; i < tvs.Length; i++)
                {
                    if (tvs[i].TypeCode == (int)DxfCode.ExtendedDataAsciiString && tvs[i].Value != null)
                        return tvs[i].Value.ToString();
                }
            }
            finally { rb.Dispose(); }
            return null;
        }

        public static DuctTeeParams ReadFromEntity(Entity ent)
        {
            string raw = ReadRawFromEntity(ent);
            return Deserialize(raw);
        }
    }
}
