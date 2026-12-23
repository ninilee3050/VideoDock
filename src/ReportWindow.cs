using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

public partial class DockApp {
    void OpenReports(){
        int count=0;
        string content="";
        bool readFailed=false;
        try{content=reports.Read(out count);}
        catch(Exception){readFailed=true;count=0;}
        bool hasText=count>0 && !String.IsNullOrWhiteSpace(content);
        var area=SystemParameters.WorkArea;
        var panel=new DockPanel{Margin=new Thickness(23,20,23,19)};
        var dialog=new Window{
            Title="VideoDock  ·  오류 리포트",Owner=W,Icon=W.Icon,Content=panel,
            Width=Math.Min(750,area.Width-12),Height=Math.Min(590,area.Height-12),
            MinWidth=Math.Min(440,area.Width-12),MinHeight=Math.Min(375,area.Height-12),
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            FontFamily=W.FontFamily,FontSize=14,Foreground=W.Foreground,Background=Brushes.White,
            Language=W.Language,UseLayoutRounding=true
        };
        var muted=(Brush)W.FindResource("muted");
        var blue=(Brush)W.FindResource("blue");
        var header=new StackPanel();
        DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        var title=new StackPanel{Orientation=Orientation.Horizontal};
        title.Children.Add(new TextBlock{Text="오류 리포트",FontSize=21,FontWeight=FontWeights.Bold});
        title.Children.Add(new Border{
            Background=new SolidColorBrush(Color.FromRgb(232,239,255)),CornerRadius=new CornerRadius(7),
            Padding=new Thickness(9,3,9,3),Margin=new Thickness(11,0,0,0),VerticalAlignment=VerticalAlignment.Center,
            Child=new TextBlock{Text=readFailed?"읽기 실패":count+"건",FontWeight=FontWeights.SemiBold,FontSize=13,Foreground=blue}
        });
        header.Children.Add(title);
        header.Children.Add(new TextBlock{
            Text="포터블 폴더에 최근 200건을 저장합니다. 영상 주소·제목과 파일 경로는 기록하지 않습니다.",
            TextWrapping=TextWrapping.Wrap,Foreground=muted,Margin=new Thickness(0,8,0,4)
        });
        header.Children.Add(new TextBlock{
            Text="자동 전송되지 않습니다. 분석을 요청할 때 내용을 복사하거나 VideoDock-errors.txt를 첨부하세요.",
            TextWrapping=TextWrapping.Wrap,Foreground=muted,Margin=new Thickness(0,0,0,14)
        });
        if(reports.LastFailure || readFailed){
            header.Children.Add(new TextBlock{
                Text=(readFailed?"저장된 리포트를 읽을 수 없습니다.":"마지막 오류를 저장하지 못했습니다.")+" 폴더 권한과 파일 사용 상태를 확인하세요.",
                Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)
            });
        }

        var footer=new DockPanel{Margin=new Thickness(0,15,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        var close=new Button{Content="닫기",Style=(Style)W.FindResource("primary"),Width=80,IsCancel=true};
        var copy=new Button{Content="전체 복사",Style=(Style)W.FindResource(typeof(Button)),IsEnabled=hasText,Margin=new Thickness(8,0,8,0)};
        var folder=new Button{Content="폴더 열기",Style=(Style)W.FindResource(typeof(Button)),ToolTip=@"Data\Reports"};
        DockPanel.SetDock(folder,Dock.Left);footer.Children.Add(folder);
        DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
        DockPanel.SetDock(copy,Dock.Right);footer.Children.Add(copy);
        var note=new TextBlock{
            Text=hasText?"최신순":"",Foreground=muted,FontSize=13,VerticalAlignment=VerticalAlignment.Center,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(12,0,0,0)
        };
        footer.Children.Add(note);
        folder.Click+=delegate{
            try{reports.EnsureFolder();OpenFolder(reports.DirectoryPath);}
            catch(Exception){note.Text="폴더를 열 수 없습니다.";note.Foreground=Brushes.Firebrick;}
        };
        copy.Click+=delegate{
            try{Clipboard.SetText(content);note.Text=count+"건 복사 완료";note.Foreground=blue;}
            catch(Exception){note.Text="복사 실패";note.Foreground=Brushes.Firebrick;}
        };

        var frame=new Border{
            Background=new SolidColorBrush(Color.FromRgb(248,250,254)),CornerRadius=new CornerRadius(10),
            BorderBrush=new SolidColorBrush(Color.FromRgb(218,225,239)),BorderThickness=new Thickness(1)
        };
        panel.Children.Add(frame);
        if(hasText){
            var body=new TextBox{
                IsReadOnly=true,Text=content,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,
                Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(15,12,12,12),
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Foreground=W.Foreground
            };
            AutomationProperties.SetName(body,"오류 리포트 내용");
            frame.Child=body;
            dialog.Loaded+=delegate{body.Focus();body.ScrollToHome();};
        }else{
            frame.Child=new TextBlock{
                Text=readFailed?"파일을 확인한 뒤 다시 열어 주세요.":reports.LastFailure?"열 수 있는 기록이 없습니다.":"아직 기록된 오류가 없습니다.\n실패하거나 일부만 저장된 작업이 여기에 표시됩니다.",
                Foreground=muted,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12),LineHeight=24
            };
            dialog.Loaded+=delegate{close.Focus();};
        }
        dialog.ShowDialog();
    }
}
