using System;

namespace TaiAiAddin.Models
{
    /// <summary>
    /// Đại diện 1 Block MEP trong Thư Viện DWG hoặc trong bản vẽ AutoCAD hiện tại (POCO độc lập ObjectId).
    /// </summary>
    public class QuickBlockItem
    {
        public string BlockName { get; set; }
        public string DisplayName { get; set; }
        public string Category { get; set; }      // ELEC, HVAC, CTN, PCCC, DRAWING
        public string SubCategory { get; set; }   // Ống điện, Thang máng, BOX ĐIỆN, Thiết bị, Miệng gió...
        public string FilePath { get; set; }      // Đường dẫn file .dwg (rỗng nếu IsFromDrawing = true)
        public bool IsFromDrawing { get; set; }
        public string SearchText { get; set; }    // Chuỗi không dấu chuẩn hóa để lọc tức thì
        public string DefaultLayer { get; set; }

        public string CategoryBadge
        {
            get
            {
                if (IsFromDrawing) return "BẢN VẼ";
                if (!string.IsNullOrEmpty(SubCategory)) return SubCategory;
                return Category ?? "MEP";
            }
        }
    }
}
