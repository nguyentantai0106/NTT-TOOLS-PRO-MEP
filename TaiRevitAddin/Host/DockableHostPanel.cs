using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace TaiRevitAddin.Host
{
    /// <summary>
    /// Vỏ DockablePane cố định đăng ký 1 lần duy nhất khi Revit mở.
    /// Phần nội dung bên trong (Content) được hoán đổi nóng 100% mỗi khi bấm ⚡ Hot Reload!
    /// </summary>
    public class DockableHostPanel : UserControl, IDockablePaneProvider
    {
        public static readonly DockablePaneId PaneId = new DockablePaneId(new Guid("E4C9A712-3B51-4F82-9D60-A12E88C4B205"));
        private readonly ContentControl _hostContent;

        public DockableHostPanel()
        {
            Background = new SolidColorBrush(Color.FromRgb(22, 26, 35));
            _hostContent = new ContentControl
            {
                Content = new TextBlock
                {
                    Text = "Đang nạp NTT REVIT AI Tools...",
                    Foreground = Brushes.White,
                    Margin = new Thickness(12)
                }
            };
            Content = _hostContent;
        }

        public void SetInnerContent(FrameworkElement element)
        {
            _hostContent.Content = element;
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = this;
            data.InitialState = new DockablePaneState
            {
                DockPosition = DockPosition.Left,
                MinimumWidth = 260,
                MinimumHeight = 400
            };
            data.VisibleByDefault = true;
        }
    }
}
