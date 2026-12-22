using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace B01PDF;

public partial class MainWindow
{
    private static readonly Dictionary<string, string> Korean = new()
    {
        ["Open"] = "열기", ["Save As"] = "다른 이름으로 저장", ["Print"] = "인쇄",
        ["Fit Width"] = "너비 맞춤", ["Fit Page"] = "페이지 맞춤",
        ["1 Page"] = "한 페이지", ["2 Pages"] = "두 페이지", ["Scroll"] = "스크롤",
        ["PDF Editor"] = "PDF 편집", ["Settings"] = "설정", ["Notes"] = "메모",
        ["Previous page"] = "이전 페이지", ["Next page"] = "다음 페이지", ["Hide note icons"] = "메모 아이콘 숨기기", ["Sidebar"] = "사이드바", ["Minimize"] = "최소화", ["Maximize"] = "최대화", ["Close"] = "닫기",
        ["Language"] = "언어", ["English"] = "English", ["Korean"] = "한국어",
        ["Appearance"] = "테마", ["Dark"] = "다크", ["Light"] = "라이트",
        ["Image filter"] = "이미지 필터", ["Original"] = "원본", ["Sharp"] = "선명하게",
        ["Remember last page position"] = "마지막 페이지 위치 기억",
        ["Restore the last page when reopening a PDF."] = "PDF를 다시 열면 마지막으로 읽은 페이지를 표시합니다.",
        ["Keyboard shortcuts"] = "키보드 단축키", ["Restore Default Shortcuts"] = "기본 단축키 복원",
        ["Updates"] = "업데이트", ["Check for Updates"] = "업데이트 확인",
        ["Zoom In"] = "확대", ["Zoom Out"] = "축소", ["Quit"] = "종료",
        ["Cancel"] = "취소", ["OK"] = "확인", ["Save"] = "저장", ["Don't Save"] = "저장하지 않음",
        ["Add blank"] = "빈 페이지 추가", ["Import PDF"] = "PDF 가져오기", ["Add images"] = "이미지 추가", ["Image files"] = "이미지 파일", ["Adding images"] = "이미지 추가 중", ["Image import failed"] = "이미지 추가 실패", ["Delete"] = "삭제",
        ["↑ Move up"] = "↑ 위로 이동", ["↓ Move down"] = "↓ 아래로 이동",
        ["Thumbnail size"] = "썸네일 크기", ["Page"] = "페이지", ["Note"] = "메모", ["PDF Notes"] = "PDF 메모",
        ["New"] = "새 메모", ["Save Note"] = "메모 저장",
        ["Open a PDF first."] = "먼저 PDF를 열어 주세요.",
        ["Open or drop a PDF to begin."] = "PDF를 열거나 끌어 놓으세요.",
        ["Double-click or drop a PDF"] = "PDF를 더블클릭하거나 끌어 놓으세요.",
        ["Unsaved changes"] = "저장되지 않은 변경 사항",
        ["Save changes?"] = "변경 사항을 저장하시겠습니까?",
        ["Your PDF has unsaved changes."] = "PDF에 저장되지 않은 변경 사항이 있습니다.",
        ["Delete this note?"] = "이 메모를 삭제하시겠습니까?",
        ["Delete page"] = "페이지 삭제", ["Delete selected page?"] = "선택한 페이지를 삭제하시겠습니까?",
        ["PDF password"] = "PDF 암호", ["Enter the document password."] = "PDF 문서의 암호를 입력하세요.",
        ["PDF documents"] = "PDF 문서", ["Error"] = "오류",
        ["Invalid or conflicting shortcut: "] = "잘못되었거나 중복된 단축키: ",
        ["This WPF prototype has its own build. Stable Python releases are available on GitHub."] = "이 WPF 프로토타입은 별도 빌드입니다. 기존 안정 버전은 GitHub에서 확인할 수 있습니다.",
        ["Saving"] = "저장 중", ["Printing"] = "인쇄 중", ["Save complete"] = "저장 완료", ["Print submitted"] = "인쇄 전송 완료", ["Operation cancelled"] = "작업 취소됨", ["Operation failed"] = "작업 실패", ["Cancelling"] = "취소 중", ["ESC to cancel"] = "ESC로 취소", ["Preparing"] = "준비 중", ["Could not save settings: "] = "설정을 저장할 수 없습니다: ",
        ["Could not load settings: "] = "설정을 불러올 수 없습니다: "
    };

    private string L(string text) => preferences.Korean ? Korean.GetValueOrDefault(text, text) : text;

    private void ApplyLanguage()
    {
        OpenButton.ToolTip = L("Open") + " (Ctrl+O)";
        System.Windows.Automation.AutomationProperties.SetName(OpenButton, L("Open"));
        SaveButton.ToolTip = L("Save") + " (Ctrl+S)";
        System.Windows.Automation.AutomationProperties.SetName(SaveButton, L("Save"));
        PreviousButton.ToolTip = L("Previous page");
        NextButton.ToolTip = L("Next page");
        SaveAsButton.ToolTip = L("Save As") + " (Ctrl+Shift+S)";
        System.Windows.Automation.AutomationProperties.SetName(SaveAsButton, L("Save As"));
        PrintButton.ToolTip = L("Print") + " (Ctrl+P)";
        System.Windows.Automation.AutomationProperties.SetName(PrintButton, L("Print"));
        FitWidth.Content = L("Fit Width");
        FitPage.Content = L("Fit Page");
        EditorButton.Content = L("PDF Editor");
        SettingsButton.Content = L("Settings");
        SidebarButton.ToolTip = L("Sidebar") + " (F9)";
        string[] modes = ["1 Page", "2 Pages", "Scroll"];
        for (int i = 0; i < modes.Length; i++)
            ((ComboBoxItem)Mode.Items[i]).Content = L(modes[i]);
        MinimizeButton.ToolTip = L("Minimize");
        MaximizeButton.ToolTip = L("Maximize");
        CloseButton.ToolTip = L("Close");
        SidebarThumbnailSlider.ToolTip = L("Thumbnail size");
        Empty.Text = L("Double-click or drop a PDF");
        if (document == null) Status.Text = L("Open or drop a PDF to begin.");
        UpdateNoteCount();
    }

    private void MinimizeClick(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void UpdateMaximizeIcon()
    {
        MaximizeIcon.Data = Geometry.Parse(WindowState == WindowState.Maximized ? "M 3 1 H 11 V 9 M 1 3 H 9 V 11 H 1 Z" : "M 1 1 H 11 V 11 H 1 Z");
    }
    private void CloseClick(object s, RoutedEventArgs e) => Close();

    private Point? noteLocation;
    private int noteLocationPage = -1;
    private void ViewerMenuOpening(object s, ContextMenuEventArgs e)
    {
        if (document == null) { e.Handled = true; return; }
        noteLocation = null;
        noteLocationPage = -1;
        if (Mouse.DirectlyOver is DependencyObject hit)
        {
            while (hit is Visual)
            {
                if (hit is Image { Tag: int index } && index >= 0 && index < pages.Length)
                {
                    var position = Mouse.GetPosition((Image)hit);
                    var image = (Image)hit;
                    if (image.ActualWidth > 0 && image.ActualHeight > 0)
                    {
                        noteLocation = new Point(Math.Clamp(position.X / image.ActualWidth, 0, 1), Math.Clamp(position.Y / image.ActualHeight, 0, 1));
                        noteLocationPage = index;
                    }
                    if (current != index)
                    {
                        current = index;
                        syncing = true;
                        PageInput.Text = (index + 1).ToString();
                        SelectSidebarPage();
                        syncing = false;
                    }
                    break;
                }
                hit = VisualTreeHelper.GetParent(hit);
            }
        }
        UpdateNoteCount();
        Viewer.ContextMenu.Resources.MergedDictionaries.Clear();
        Viewer.ContextMenu.Resources.MergedDictionaries.Add(Resources);
    }

    private void InstallDialogChrome(Window window)
    {
        window.WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 34, ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0)
        });
        window.Loaded += (_, _) =>
        {
            if (window.Content is not UIElement body || body is DockPanel { Tag: "dialog-shell" }) return;
            window.Content = null;
            var shell = new DockPanel { Tag = "dialog-shell" };
            var header = new DockPanel { Height = 34, LastChildFill = true };
            header.SetResourceReference(Panel.BackgroundProperty, "Panel");
            DockPanel.SetDock(header, Dock.Top);
            var close = ActionButton("×", window.Close);
            close.ToolTip = L("Close");
            close.Width = 46;
            close.Height = 32;
            close.Padding = new Thickness(0);
            close.Content = new System.Windows.Shapes.Path { Width = 14, Height = 14, Data = Geometry.Parse("M 1 1 L 13 13 M 13 1 L 1 13"), StrokeThickness = 1.5, Stretch = Stretch.None };
            ((System.Windows.Shapes.Path)close.Content).SetBinding(System.Windows.Shapes.Path.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = close });
            close.Margin = new Thickness(0);
            DockPanel.SetDock(close, Dock.Right);
            WindowChrome.SetIsHitTestVisibleInChrome(close, true);
            header.Children.Add(close);
            header.Children.Add(new TextBlock
            {
                Text = window.Title, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(13, 0, 0, 0)
            });
            shell.Children.Add(header);
            shell.Children.Add(body);
            window.Content = shell;
        };
    }

    private int Ask(string title, string text, params string[] actions)
    {
        var window = Dialog(title, 430, 185);
        window.ResizeMode = ResizeMode.NoResize;
        window.MinHeight = 160;
        window.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? this;
        var root = new DockPanel { Margin = new Thickness(20, 12, 20, 16) };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 12), VerticalAlignment = VerticalAlignment.Center };
        root.Children.Add(label);
        int result = -1;
        for (int i = 0; i < actions.Length; i++)
        {
            int selected = i;
            var button = ActionButton(actions[i], () => { result = selected; window.Close(); });
            if (i == 0)
            {
                button.Background = new SolidColorBrush(Color.FromRgb(84, 104, 231));
                button.Foreground = Brushes.White;
                button.IsDefault = true;
            }
            if (i == actions.Length - 1 && actions.Length > 1) button.IsCancel = true;
            footer.Children.Add(button);
        }
        window.Content = root;
        window.ShowDialog();
        return result;
    }

    private async void SaveCurrentClick(object s, RoutedEventArgs e) => await TrySaveCurrentAsync();
    private Task<bool> TrySaveCurrentAsync() => document == null ? Task.FromResult(true) : SaveDocumentAsync(path);
}


