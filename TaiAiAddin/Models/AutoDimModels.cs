using System;

namespace TaiAiAddin.Models
{
    public enum AutoDimMeasureMode
    {
        Centerline = 0,
        Edge = 1
    }

    public class AutoDimOptions
    {
        public string DimStyleName { get; set; }
        public int ScaleRatio { get; set; }
        public AutoDimMeasureMode MeasureMode { get; set; }
        public bool AddOverallDim { get; set; }
        public bool AntiOverlap { get; set; }
        public string LayerName { get; set; }

        public AutoDimOptions()
        {
            DimStyleName = "";
            ScaleRatio = 100;
            MeasureMode = AutoDimMeasureMode.Centerline;
            AddOverallDim = true;
            AntiOverlap = true;
            LayerName = "MEP_DIM";
        }

        public AutoDimOptions Clone()
        {
            return new AutoDimOptions
            {
                DimStyleName = this.DimStyleName ?? "",
                ScaleRatio = this.ScaleRatio > 0 ? this.ScaleRatio : 100,
                MeasureMode = this.MeasureMode,
                AddOverallDim = this.AddOverallDim,
                AntiOverlap = this.AntiOverlap,
                LayerName = string.IsNullOrWhiteSpace(this.LayerName) ? "MEP_DIM" : this.LayerName
            };
        }
    }
}
