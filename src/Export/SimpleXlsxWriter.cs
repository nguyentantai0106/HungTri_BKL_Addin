using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using HungTri.BklAddin.Core;

namespace HungTri.BklAddin.Export
{
    /// <summary>
    /// Pure .NET Framework 4.8 OpenXML (.xlsx) writer — zero NuGet dependencies, no Excel installation required.
    /// Generates multi-sheet formatted Excel workbooks with HƯNG TRÍ navy header (#262B85).
    /// </summary>
    public static class SimpleXlsxWriter
    {
        private class SheetSpec
        {
            public string Name;
            public List<RowSpec> Rows = new List<RowSpec>();
            public double[] ColWidths;
            public string AutoFilterRef;
        }

        private class RowSpec
        {
            public List<CellSpec> Cells = new List<CellSpec>();
            public double Height;
        }

        private class CellSpec
        {
            public bool IsNumber;
            public string Text;
            public double Number;
            public int StyleIndex; // 0=Normal, 1=Title, 2=Subtitle, 3=TableHeader, 4=Number2, 5=TotalLabel, 6=TotalNumber, 7=Warn
        }

        public static void ExportTakeoffToXlsx(
            string filePath,
            string drawingName,
            List<TakeoffSummaryRow> summaryRows,
            List<TakeoffItem> detailItems,
            double wastePercent,
            string scopeTitle)
        {
            List<SheetSpec> sheets = new List<SheetSpec>();

            bool isElectricalOnly = summaryRows != null && summaryRows.Count > 0;
            if (isElectricalOnly)
            {
                foreach (TakeoffSummaryRow r in summaryRows)
                {
                    string sl = (r.SystemLabel ?? "").Trim().ToUpperInvariant();
                    if (sl != "TMC" && sl != "DIEN")
                    {
                        isElectricalOnly = false;
                        break;
                    }
                }
            }

            // Sheet 1: Tong hop BKL
            SheetSpec s1 = new SheetSpec();
            s1.Name = "Tong_Hop_BKL";

            s1.Rows.Add(MakeBannerRow("CÔNG TY CỔ PHẦN CÔNG NGHIỆP LẠNH HƯNG TRÍ — BẢNG BÓC KHỐI LƯỢNG DỰ THẦU", 1, 26));
            s1.Rows.Add(MakeBannerRow(string.Format("Bản vẽ: {0}  |  Phạm vi: {1}  |  Ngày xuất: {2:dd/MM/yyyy HH:mm}  |  Hệ số hao hụt: {3:0.#}%",
                drawingName ?? "", scopeTitle ?? "BKL Đa hệ", DateTime.Now, wastePercent), 2, 20));
            s1.Rows.Add(new RowSpec { Height = 8 });

            if (isElectricalOnly)
            {
                // Electrical / TMC BOQ layout: NO sheet metal area (m²) columns, ĐVT placed right after KL,
                // centered STT/Hệ thống/Màu sắc/Dày/KL/ĐVT/KL+HH, system displayed as "Hệ thống điện", plus Diễn giải chi tiết!
                s1.ColWidths = new double[] { 6, 16, 40, 22, 18, 34, 11, 12, 9, 12, 64 };
                s1.Rows.Add(MakeHeaderRow(new string[]
                {
                    "STT", "Hệ thống", "Loại vật tư", "Màu sắc", "Phân loại", "Quy cách",
                    "Dày (mm)", "KL", "ĐVT", "KL + HH", "Diễn giải chi tiết"
                }));

                int stt = 1;
                double totLen = 0, totLenW = 0;
                int totPcs = 0;
                int totVtpRows = 0;
                foreach (TakeoffSummaryRow r in summaryRows)
                {
                    bool isLen = string.Equals(r.PrimaryUnit, "m", StringComparison.OrdinalIgnoreCase);
                    double qtyVal = isLen ? r.TotalLengthM : (double)r.Count;
                    double qtyWithWaste = isLen ? r.TotalLengthWithWasteM : (double)r.Count;

                    RowSpec row = new RowSpec { Height = 19 };
                    row.Cells.Add(NumCell(stt++, 8));
                    row.Cells.Add(TextCell("Hệ thống điện", 8));
                    row.Cells.Add(TextCell(r.MaterialName, 0));
                    row.Cells.Add(TextCell(ExtractColorDisplay(r.MaterialName, null), 8));
                    row.Cells.Add(TextCell(r.ShapeKindLabel, 0));
                    row.Cells.Add(TextCell(r.SizeSpec, 0));
                    row.Cells.Add(r.SheetThicknessMm > 0 ? NumCell(r.SheetThicknessMm, 9) : TextCell("-", 8));
                    row.Cells.Add(isLen ? NumCell(qtyVal, 9) : NumCell(qtyVal, 8));
                    row.Cells.Add(TextCell(r.PrimaryUnit, 8));
                    row.Cells.Add(isLen ? NumCell(qtyWithWaste, 9) : NumCell(qtyWithWaste, 8));
                    row.Cells.Add(TextCell(r.FormulaDetail ?? "", 0));
                    s1.Rows.Add(row);

                    if (isLen) { totLen += r.TotalLengthM; totLenW += r.TotalLengthWithWasteM; }
                    else if (string.Equals(r.ShapeKindLabel, "Vật tư phụ", StringComparison.OrdinalIgnoreCase)) { totVtpRows++; }
                    else { totPcs += r.Count; }
                }

                if (summaryRows.Count > 0)
                {
                    s1.AutoFilterRef = string.Format("A4:{0}{1}", ColIndexToLetter(s1.ColWidths.Length - 1), 4 + summaryRows.Count);
                }

                // Grand Total Row (Electrical)
                RowSpec totalRow = new RowSpec { Height = 22 };
                totalRow.Cells.Add(TextCell("", 10));
                totalRow.Cells.Add(TextCell("TỔNG CỘNG", 10));
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(TextCell("", 10));
                totalRow.Cells.Add(TextCell("", 5));
                string summaryNote = totVtpRows > 0
                    ? string.Format(CultureInfo.InvariantCulture, "Tổng dài: {0:0.00} m | PK/TB: {1} cái | VTP: {2} hạng mục", totLen, totPcs, totVtpRows)
                    : string.Format(CultureInfo.InvariantCulture, "Tổng dài: {0:0.00} m | Tổng thiết bị/PK: {1} cái", totLen, totPcs);
                totalRow.Cells.Add(TextCell(summaryNote, 5));
                totalRow.Cells.Add(TextCell("", 10));
                totalRow.Cells.Add(NumCell(totLen, 11));
                totalRow.Cells.Add(TextCell("m", 10));
                totalRow.Cells.Add(NumCell(totLenW, 11));
                totalRow.Cells.Add(TextCell("", 5));
                s1.Rows.Add(totalRow);
            }
            else
            {
                s1.ColWidths = new double[] { 6, 13, 30, 22, 18, 28, 11, 10, 13, 13, 10, 14, 14, 48 };
                s1.Rows.Add(MakeHeaderRow(new string[]
                {
                    "STT", "Hệ thống", "Loại vật tư", "Màu sắc", "Phân loại", "Quy cách",
                    "Dày tôn (mm)", "SL (cái)", "Dài (m)", "DT tôn (m²)",
                    "ĐVT", "Dài + HH (m)", "DT + HH (m²)", "Diễn giải chi tiết"
                }));

                int stt = 1;
                int totCount = 0;
                double totLen = 0, totArea = 0, totLenW = 0, totAreaW = 0;
                foreach (TakeoffSummaryRow r in summaryRows)
                {
                    RowSpec row = new RowSpec { Height = 19 };
                    row.Cells.Add(NumCell(stt++, 0));
                    row.Cells.Add(TextCell(r.SystemLabel, 0));
                    row.Cells.Add(TextCell(r.MaterialName, 0));
                    row.Cells.Add(TextCell(ExtractColorDisplay(r.MaterialName, null), 8));
                    row.Cells.Add(TextCell(r.ShapeKindLabel, 0));
                    row.Cells.Add(TextCell(r.SizeSpec, 0));
                    row.Cells.Add(r.SheetThicknessMm > 0 ? NumCell(r.SheetThicknessMm, 4) : TextCell("-", 0));
                    row.Cells.Add(NumCell(r.Count, 0));
                    row.Cells.Add(NumCell(r.TotalLengthM, 4));
                    row.Cells.Add(NumCell(r.TotalAreaM2, 4));
                    row.Cells.Add(TextCell(r.PrimaryUnit, 0));
                    row.Cells.Add(NumCell(r.TotalLengthWithWasteM, 4));
                    row.Cells.Add(NumCell(r.TotalAreaWithWasteM2, 4));
                    row.Cells.Add(TextCell(r.FormulaDetail ?? "", 0));
                    s1.Rows.Add(row);

                    totCount += r.Count;
                    totLen += r.TotalLengthM;
                    totArea += r.TotalAreaM2;
                    totLenW += r.TotalLengthWithWasteM;
                    totAreaW += r.TotalAreaWithWasteM2;
                }

                if (summaryRows != null && summaryRows.Count > 0)
                {
                    s1.AutoFilterRef = string.Format("A4:{0}{1}", ColIndexToLetter(s1.ColWidths.Length - 1), 4 + summaryRows.Count);
                }

                // Grand Total Row
                RowSpec totalRow = new RowSpec { Height = 22 };
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(TextCell("TỔNG CỘNG", 5));
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(NumCell(totCount, 5));
                totalRow.Cells.Add(NumCell(totLen, 6));
                totalRow.Cells.Add(NumCell(totArea, 6));
                totalRow.Cells.Add(TextCell("", 5));
                totalRow.Cells.Add(NumCell(totLenW, 6));
                totalRow.Cells.Add(NumCell(totAreaW, 6));
                totalRow.Cells.Add(TextCell("", 5));
                s1.Rows.Add(totalRow);
            }

            sheets.Add(s1);

            // Sheet 2: Chi tiet doi tuong
            SheetSpec s2 = new SheetSpec();
            s2.Name = "Chi_Tiet_Doi_Tuong";

            s2.Rows.Add(MakeBannerRow("HƯNG TRÍ — BẢNG CHI TIẾT ĐỐI TƯỢNG & KIỂM SOÁT QA", 1, 24));
            s2.Rows.Add(new RowSpec { Height = 6 });

            if (isElectricalOnly)
            {
                s2.ColWidths = new double[] { 6, 11, 14, 24, 16, 26, 22, 16, 28, 18, 11, 12, 16, 28 };
                s2.Rows.Add(MakeHeaderRow(new string[]
                {
                    "STT", "Handle", "Hệ thống", "Layer gốc", "Loại CAD", "Vật tư", "Màu sắc",
                    "Phân loại", "Quy cách", "EL / BOP", "Dài (m)", "Cao độ H (m)",
                    "Trạng thái QA", "Ghi chú"
                }));

                int dStt = 1;
                foreach (TakeoffItem it in detailItems)
                {
                    int st = it.IsWarning ? 7 : 0;
                    int cst = it.IsWarning ? 7 : 8;
                    int nst = it.IsWarning ? 7 : 4;
                    bool isPureVert = it.VerticalHeightM > 0.001 && Math.Abs(it.LengthM - it.VerticalHeightM) < 0.05;
                    RowSpec row = new RowSpec { Height = 18 };
                    row.Cells.Add(NumCell(dStt++, 8));
                    row.Cells.Add(TextCell(it.Handle, 8));
                    row.Cells.Add(TextCell("Hệ thống điện", 8));
                    row.Cells.Add(TextCell(it.Layer, st));
                    row.Cells.Add(TextCell(it.SourceEntityType, st));
                    row.Cells.Add(TextCell(it.MaterialName, st));
                    row.Cells.Add(TextCell(ExtractColorDisplay(it.MaterialName, it.Layer), cst));
                    row.Cells.Add(TextCell(it.ShapeKindLabel, st));
                    row.Cells.Add(TextCell(it.SizeSpec, st));
                    row.Cells.Add(TextCell(it.ElevationText, st));
                    row.Cells.Add(isPureVert ? TextCell("-", st) : NumCell(it.LengthM, nst));
                    row.Cells.Add(NumCell(it.VerticalHeightM, nst));
                    row.Cells.Add(TextCell(it.StatusLabel, st));
                    row.Cells.Add(TextCell(it.StatusNote, st));
                    s2.Rows.Add(row);
                }

                if (detailItems != null && detailItems.Count > 0)
                {
                    s2.AutoFilterRef = string.Format("A3:{0}{1}", ColIndexToLetter(s2.ColWidths.Length - 1), 3 + detailItems.Count);
                }
            }
            else
            {
                s2.ColWidths = new double[] { 6, 12, 12, 24, 14, 24, 22, 16, 18, 16, 11, 11, 12, 16, 20, 28 };
                s2.Rows.Add(MakeHeaderRow(new string[]
                {
                    "STT", "Handle", "Hệ thống", "Layer gốc", "Loại CAD", "Vật tư", "Màu sắc",
                    "Phân loại", "Quy cách", "EL / BOP", "W đo (mm)", "Dài (m)", "DT (m²)",
                    "Text bắt được", "Trạng thái QA", "Ghi chú"
                }));

                int dStt = 1;
                foreach (TakeoffItem it in detailItems)
                {
                    int st = it.IsWarning ? 7 : 0;
                    int cst = it.IsWarning ? 7 : 8;
                    int nst = it.IsWarning ? 7 : 4;
                    RowSpec row = new RowSpec { Height = 18 };
                    row.Cells.Add(NumCell(dStt++, 8));
                    row.Cells.Add(TextCell(it.Handle, 8));
                    row.Cells.Add(TextCell(it.SystemLabel, 8));
                    row.Cells.Add(TextCell(it.Layer, st));
                    row.Cells.Add(TextCell(it.SourceEntityType, st));
                    row.Cells.Add(TextCell(it.MaterialName, st));
                    row.Cells.Add(TextCell(ExtractColorDisplay(it.MaterialName, it.Layer), cst));
                    row.Cells.Add(TextCell(it.ShapeKindLabel, st));
                    row.Cells.Add(TextCell(it.SizeSpec, st));
                    row.Cells.Add(TextCell(it.ElevationText, st));
                    row.Cells.Add(NumCell(it.GeomWidthMm, nst));
                    row.Cells.Add(NumCell(it.LengthM, nst));
                    row.Cells.Add(NumCell(it.AreaM2, nst));
                    row.Cells.Add(TextCell(it.MatchedText, st));
                    row.Cells.Add(TextCell(it.StatusLabel, st));
                    row.Cells.Add(TextCell(it.StatusNote, st));
                    s2.Rows.Add(row);
                }

                if (detailItems != null && detailItems.Count > 0)
                {
                    s2.AutoFilterRef = string.Format("A3:{0}{1}", ColIndexToLetter(s2.ColWidths.Length - 1), 3 + detailItems.Count);
                }
            }
            sheets.Add(s2);

            WriteWorkbook(filePath, sheets);
        }

        private static string ExtractColorDisplay(string materialName, string layerName)
        {
            string mat = (materialName ?? "").Trim();
            if (!string.IsNullOrEmpty(mat))
            {
                int idx = mat.IndexOf(" - màu ", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    string raw = mat.Substring(idx + 3).Trim();
                    if (raw.Length > 0)
                    {
                        return char.ToUpper(raw[0], CultureInfo.CurrentCulture) + raw.Substring(1);
                    }
                }
                int dashIdx = mat.LastIndexOf(" - ", StringComparison.Ordinal);
                if (dashIdx >= 0 && dashIdx + 3 < mat.Length)
                {
                    string tail = mat.Substring(dashIdx + 3).Trim();
                    if (tail.StartsWith("#", StringComparison.Ordinal) ||
                        tail.StartsWith("RAL", StringComparison.OrdinalIgnoreCase))
                    {
                        return tail;
                    }
                }
                if (mat.IndexOf("HDG", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mat.IndexOf("nhúng nóng", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return "HDG (Mạ kẽm)";
                }
                if (mat.IndexOf("tôn mạ kẽm", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return "TMK (Mạ kẽm)";
                }
            }

            string lay = (layerName ?? "").Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(lay))
            {
                if (lay.EndsWith("_CAM") || lay.Contains("_CAM_")) return "Màu cam";
                if (lay.EndsWith("_DEN") || lay.Contains("_DEN_")) return "Màu đen";
                if (lay.EndsWith("_XANH_DUONG")) return "Màu xanh dương";
                if (lay.EndsWith("_XANH_LA")) return "Màu xanh lá";
                if (lay.EndsWith("_XAM") || lay.Contains("_XAM_")) return "Màu xám";
                if (lay.EndsWith("_VANG") || lay.Contains("_VANG_")) return "Màu vàng";
                if (lay.EndsWith("_DO") || lay.Contains("_DO_")) return "Màu đỏ";
                if (lay.EndsWith("_TRANG") || lay.Contains("_TRANG_")) return "Màu trắng";
            }

            return "-";
        }

        private static RowSpec MakeBannerRow(string text, int styleIdx, double height)
        {
            RowSpec r = new RowSpec { Height = height };
            r.Cells.Add(TextCell(text, styleIdx));
            return r;
        }

        private static RowSpec MakeHeaderRow(string[] headers)
        {
            RowSpec r = new RowSpec { Height = 24 };
            foreach (string h in headers)
            {
                r.Cells.Add(TextCell(h, 3));
            }
            return r;
        }

        private static CellSpec TextCell(string s, int styleIdx)
        {
            return new CellSpec { IsNumber = false, Text = s ?? "", StyleIndex = styleIdx };
        }

        private static CellSpec NumCell(double n, int styleIdx)
        {
            return new CellSpec { IsNumber = true, Number = double.IsNaN(n) || double.IsInfinity(n) ? 0.0 : n, StyleIndex = styleIdx };
        }

        private static void WriteWorkbook(string filePath, List<SheetSpec> sheets)
        {
            if (File.Exists(filePath)) File.Delete(filePath);

            using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                AddEntry(zip, "[Content_Types].xml", BuildContentTypesXml(sheets.Count));
                AddEntry(zip, "_rels/.rels", BuildRootRelsXml());
                AddEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets));
                AddEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(sheets.Count));
                AddEntry(zip, "xl/styles.xml", BuildStylesXml());

                for (int i = 0; i < sheets.Count; i++)
                {
                    AddEntry(zip, string.Format("xl/worksheets/sheet{0}.xml", i + 1), BuildSheetXml(sheets[i]));
                }
            }
        }

        private static void AddEntry(ZipArchive zip, string path, string content)
        {
            ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            using (StreamWriter sw = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
            {
                sw.Write(content);
            }
        }

        private static string BuildContentTypesXml(int sheetCount)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (int i = 1; i <= sheetCount; i++)
            {
                sb.AppendFormat("<Override PartName=\"/xl/worksheets/sheet{0}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>", i);
            }
            sb.Append("</Types>");
            return sb.ToString();
        }

        private static string BuildRootRelsXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                 + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                 + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
                 + "</Relationships>";
        }

        private static string BuildWorkbookXml(List<SheetSpec> sheets)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            sb.Append("<sheets>");
            for (int i = 0; i < sheets.Count; i++)
            {
                sb.AppendFormat("<sheet name=\"{0}\" sheetId=\"{1}\" r:id=\"rId{1}\"/>",
                    SecurityElement.Escape(sheets[i].Name), i + 1);
            }
            sb.Append("</sheets></workbook>");
            return sb.ToString();
        }

        private static string BuildWorkbookRelsXml(int sheetCount)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 1; i <= sheetCount; i++)
            {
                sb.AppendFormat("<Relationship Id=\"rId{0}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{0}.xml\"/>", i);
            }
            sb.AppendFormat("<Relationship Id=\"rId{0}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>", sheetCount + 1);
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        private static string BuildStylesXml()
        {
            // Styles:
            // 0 = Normal text with thin border
            // 1 = Title (Bold 13pt Hung Tri Navy #262B85)
            // 2 = Subtitle (Italic 10pt Dark Gray)
            // 3 = Table Header (Bold 10pt White on Hung Tri Navy #262B85, centered)
            // 4 = Number 0.00 with thin border
            // 5 = Total label (Bold 10pt on soft blue #E8ECF8)
            // 6 = Total number 0.00 (Bold 10pt on soft blue #E8ECF8)
            // 7 = QA Warning (Dark red text on soft amber #FFF3CD)
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                + "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.00\"/></numFmts>"
                + "<fonts count=\"5\">"
                + "  <font><sz val=\"10\"/><name val=\"Calibri\"/></font>"
                + "  <font><b/><sz val=\"13\"/><color rgb=\"FF262B85\"/><name val=\"Calibri\"/></font>"
                + "  <font><i/><sz val=\"10\"/><color rgb=\"FF444444\"/><name val=\"Calibri\"/></font>"
                + "  <font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font>"
                + "  <font><b/><sz val=\"10\"/><color rgb=\"FF1F2366\"/><name val=\"Calibri\"/></font>"
                + "</fonts>"
                + "<fills count=\"5\">"
                + "  <fill><patternFill patternType=\"none\"/></fill>"
                + "  <fill><patternFill patternType=\"gray125\"/></fill>"
                + "  <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF262B85\"/></patternFill></fill>"
                + "  <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE8ECF8\"/></patternFill></fill>"
                + "  <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFFF3CD\"/></patternFill></fill>"
                + "</fills>"
                + "<borders count=\"2\">"
                + "  <border><left/><right/><top/><bottom/><diagonal/></border>"
                + "  <border>"
                + "    <left style=\"thin\"><color rgb=\"FFD0D7E5\"/></left>"
                + "    <right style=\"thin\"><color rgb=\"FFD0D7E5\"/></right>"
                + "    <top style=\"thin\"><color rgb=\"FFD0D7E5\"/></top>"
                + "    <bottom style=\"thin\"><color rgb=\"FFD0D7E5\"/></bottom>"
                + "  </border>"
                + "</borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"12\">"
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"0\" fontId=\"3\" fillId=\"2\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/></xf>"
                + "  <xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyNumberFormat=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"right\" vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"0\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"164\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"right\" vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"4\" borderId=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyNumberFormat=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"0\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"
                + "  <xf numFmtId=\"164\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"
                + "</cellXfs>"
                + "</styleSheet>";
        }

        private static string BuildSheetXml(SheetSpec sheet)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");

            if (sheet.ColWidths != null && sheet.ColWidths.Length > 0)
            {
                sb.Append("<cols>");
                for (int c = 0; c < sheet.ColWidths.Length; c++)
                {
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "<col min=\"{0}\" max=\"{0}\" width=\"{1:0.##}\" customWidth=\"1\"/>",
                        c + 1, sheet.ColWidths[c]);
                }
                sb.Append("</cols>");
            }

            sb.Append("<sheetData>");
            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                RowSpec row = sheet.Rows[r];
                int rowNum = r + 1;
                if (row.Height > 0)
                {
                    sb.AppendFormat(CultureInfo.InvariantCulture, "<row r=\"{0}\" ht=\"{1:0.##}\" customHeight=\"1\">", rowNum, row.Height);
                }
                else
                {
                    sb.AppendFormat("<row r=\"{0}\">", rowNum);
                }

                for (int c = 0; c < row.Cells.Count; c++)
                {
                    CellSpec cell = row.Cells[c];
                    string colRef = ColIndexToLetter(c) + rowNum.ToString(CultureInfo.InvariantCulture);
                    if (cell.IsNumber)
                    {
                        sb.AppendFormat(CultureInfo.InvariantCulture,
                            "<c r=\"{0}\" s=\"{1}\"><v>{2}</v></c>",
                            colRef, cell.StyleIndex, cell.Number);
                    }
                    else
                    {
                        string esc = SecurityElement.Escape(cell.Text ?? "");
                        sb.AppendFormat(
                            "<c r=\"{0}\" t=\"inlineStr\" s=\"{1}\"><is><t xml:space=\"preserve\">{2}</t></is></c>",
                            colRef, cell.StyleIndex, esc);
                    }
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData>");
            if (!string.IsNullOrEmpty(sheet.AutoFilterRef))
            {
                sb.AppendFormat("<autoFilter ref=\"{0}\"/>", SecurityElement.Escape(sheet.AutoFilterRef));
            }
            sb.Append("</worksheet>");
            return sb.ToString();
        }

        private static string ColIndexToLetter(int index)
        {
            string res = "";
            int n = index;
            while (n >= 0)
            {
                res = (char)('A' + (n % 26)) + res;
                n = (n / 26) - 1;
            }
            return res;
        }
    }
}
