using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;

public partial class DockApp {
    HelpGuide guide;
    void OpenHelp(){
        if(guide==null){
            guide=new HelpGuide(W,FormatNames,Combo("Format").SelectedIndex);
            guide.Window.Closed+=delegate{guide=null;};
            guide.Window.Show();
        }else{
            if(guide.Window.WindowState==WindowState.Minimized)guide.Window.WindowState=WindowState.Normal;
            guide.Window.Activate();
        }
    }
}

public class HelpGuide {
    public readonly Window Window;
    readonly ListBox topics;
    readonly ItemsControl rows;
    readonly ScrollViewer reader;
    int format;
    class Entry {
        public string Label{get;set;}
        public string Purpose{get;set;}
        public string Explanation{get;set;}
        public bool Selected{get;set;}
        public Entry(string label,string purpose,string explanation){
            Label=label;Purpose=purpose;Explanation=explanation;
        }
    }
    class Page {
        public string Name,Title,Summary;
        public Entry[] Items;
        public Page(string name,string title,string summary,params Entry[] items){
            Name=name;Title=title;Summary=summary;Items=items;
        }
    }
    readonly Page[] pages;
    T Get<T>(string name) where T:class{return (T)Window.FindName(name);}
    public HelpGuide(Window owner,string[] formats,int selected){
        using(var s=Engine.Resource("help"))Window=(Window)XamlReader.Load(s);
        Window.Owner=owner;Window.Icon=owner.Icon;
        Get<Image>("Logo").Source=((Image)owner.FindName("Logo")).Source;
        Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height-12);
        Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width-12);
        topics=Get<ListBox>("Topics");rows=Get<ItemsControl>("Rows");reader=Get<ScrollViewer>("Reader");
        format=selected;
        pages=new[]{
            new Page("저장 형식","어떤 형식으로 저장할까요?",
                "영상과 소리를 함께 보려면 MP4, 소리만 들으려면 MP3를 고르세요.",
                new Entry(formats[0],"휴대폰이나 PC에서 영상 보기","화면과 소리를 함께 저장합니다. 평소 영상 시청에 추천합니다."),
                new Entry(formats[1],"사이트가 제공하는 형식으로 보관하기","WebM 등으로 저장될 수 있습니다. 자막을 합치면 MKV가 됩니다."),
                new Entry(formats[2],"음악이나 강의를 소리로 듣기","용량이 작고 대부분의 기기에서 재생됩니다. 화면은 빠집니다."),
                new Entry(formats[3],"녹음 편집이나 영상 제작에 사용하기","소리를 압축하지 않아 편집하기 편하지만 파일이 큽니다."),
                new Entry(formats[4],"추가 음질 손실 없이 압축해 보관하기","보통 WAV보다 작습니다. 원래 음원보다 음질이 좋아지지는 않습니다."),
                new Entry(formats[5],"아이폰이나 아이패드에서 소리 듣기","용량을 아끼면서 음악을 듣기 좋습니다. 구형 기기에는 MP3를 권합니다."),
                new Entry(formats[6],"대사와 시간 정보만 따로 읽기","자막을 텍스트 파일로만 받습니다. 영상과 소리는 빠집니다."),
                new Entry(formats[7],"영상의 대표 이미지만 저장하기","영상 목록에서 보이는 표지 사진을 JPG 한 장으로 받습니다.")),
            new Page("주소와 다운로드 대상","어떤 주소를 넣으면 되나요?",
                "한 편을 받을 때는 ‘개별 영상’을 고르고, 공유 메뉴에서 복사한 링크를 붙여넣으세요.",
                new Entry("개별 영상","유튜브, 인스타그램 릴스, 틱톡 등","영상 한 편의 주소를 넣으세요. 로그인 필수 영상은 제한될 수 있습니다."),
                new Entry("붙여넣기 · 비우기","여러 주소는 한 줄에 하나씩","붙여넣기는 아래에 주소를 추가하고 비우기는 입력란만 지웁니다."),
                new Entry("미리보기","첫 주소의 영상 한 편 확인","제목, 대표 이미지, 길이와 예상 용량을 보여 줍니다. 실제 용량은 변환 방식에 따라 달라집니다."),
                new Entry("재생목록 전체","목록에 담긴 영상 받기","재생목록 주소를 넣습니다. 일부만 원하면 게시일이나 최대 영상 수를 지정하세요."),
                new Entry("유튜브 채널","채널의 일반 영상 모아 받기","채널 주소 예시   https://www.youtube.com/@BlenderOfficial"),
                new Entry("게시일 시작 · 종료","기간을 정해 받기","2025-01-01부터 2025-01-31까지 입력하면 양쪽 날짜를 포함합니다. 빈칸은 해당 날짜 제한을 없앱니다."),
                new Entry("최대 영상 수","한 주소에서 받을 수량 정하기","10을 넣으면 조건에 맞는 영상을 최대 10편까지 받습니다. 0은 제한 없음이므로 채널 전체를 받을 수 있습니다."),
                new Entry("쇼츠 · 방송 다시보기","채널에서 추가로 받을 영상 선택","일반 영상, 쇼츠, 지난 방송 순으로 확인합니다. 최대 수량은 세 종류를 합쳐 적용합니다.")),
            new Page("영상 화질","화질과 용량을 어떻게 맞출까요?",
                "평소에는 1080p 이하를 추천합니다. 용량이 부족하면 720p 이하를 선택하세요.",
                new Entry("최고 화질","가장 선명하게 보기","사이트에서 받을 수 있는 가장 높은 화질을 고릅니다. 긴 영상은 용량이 클 수 있습니다."),
                new Entry("8K · 4K 이하","큰 화면에서 선명하게 보기","8K는 4320p, 4K는 2160p에 해당합니다. 원본보다 화질이 높아지지는 않습니다."),
                new Entry("1440p · 1080p 이하","PC 모니터나 TV에서 보기","글씨가 많은 강의는 1080p부터 시도하세요. 더 세밀한 화면이 필요하면 1440p를 고르세요."),
                new Entry("720p 이하","휴대폰에서 보거나 여러 편 보관하기","보통 1080p보다 용량이 작습니다. 화면의 작은 글씨는 덜 선명할 수 있습니다."),
                new Entry("480p · 360p 이하","저장 공간이나 데이터 사용량 줄이기","가장 작은 파일이 필요할 때 선택하세요. 자막이나 작은 글씨는 읽기 어려울 수 있습니다."),
                new Entry("‘이하’의 뜻","선택한 화질을 넘지 않는 범위에서 받기","1080p 이하를 골라도 최고 화질이 720p인 영상은 720p로 받습니다. 조건에 맞는 영상이 없으면 최고 화질로 다시 시도하세요."),
                new Entry("회색으로 보일 때","저장 형식을 확인하세요","영상 화질은 MP4 동영상과 원본 형식에만 적용됩니다. 음원, 자막, 썸네일을 고르면 꺼집니다.")),
            new Page("자막과 구간","자막이나 원하는 구간만 받을 수 있나요?",
                "예를 들어 1분 30초부터 3분까지 받으려면 ‘구간 다운로드’를 켜고 01:30과 03:00을 입력하세요.",
                new Entry("자막 저장","영상 옆에 자막 파일 따로 두기","같은 언어에 등록 자막과 자동 생성 자막이 모두 있으면 등록 자막을 우선합니다. 자막 요청이 제한돼도 영상이나 음원은 계속 받습니다. 빠진 파일은 대기열에 ‘일부 저장’으로 표시됩니다."),
                new Entry("자막 언어","한국어, 영어, 일본어, 한국어 + 영어","먼저 자막 저장을 켜거나 ‘자막만’을 선택하세요. 제공되는 언어를 고르는 기능이며 새로 번역하지 않습니다."),
                new Entry("자막 합치기","재생할 때 끄고 켤 수 있는 자막 넣기","MP4나 원본 형식을 고르고 체크하세요. 별도 자막 파일도 남습니다. 자막이 안 보이면 재생기의 자막 메뉴에서 켜세요."),
                new Entry("썸네일 저장","영상 표지 사진도 함께 받기","대표 이미지가 제공되면 JPG로 저장합니다. 사진만 필요하면 저장 형식에서 ‘썸네일만’을 고르세요."),
                new Entry("구간 다운로드","영상이나 음원에서 필요한 부분만 받기","시작은 영상 길이보다 짧게, 종료는 시작보다 늦게 입력하세요. 1시간 2분 3초는 01:02:03입니다. 재생할 내용이 없는 구간은 완료로 기록하지 않습니다."),
                new Entry("전체 길이로 받기","다음 영상도 짧게 저장된다면","설정이 다음 작업에도 남습니다. ‘구간 다운로드’ 체크를 풀면 전체 길이로 저장합니다.")),
            new Page("대기열과 동시 작업","여러 파일을 어떻게 관리하나요?",
                "주소마다 설정을 다르게 하려면 먼저 ‘대기열에 추가’로 모은 뒤 ‘다운로드 시작’을 누르세요.",
                new Entry("대기열에 추가","현재 설정으로 작업 예약하기","추가한 뒤 저장 형식을 바꿔도 앞서 넣은 작업은 그대로입니다. 대기열이 실행 중이면 순서가 오면 바로 시작됩니다."),
                new Entry("다운로드 시작","입력한 주소와 대기 중인 작업 시작하기","입력란에 주소가 없어도 대기 중인 작업을 시작합니다. 주소 입력란에서는 Ctrl + Enter로도 시작할 수 있습니다."),
                new Entry("동시 작업","순서대로 받거나 최대 4개 주소 함께 받기","1개는 한 주소씩 처리합니다. 숫자를 높여도 재생목록 한 개 안의 영상은 순서대로 받습니다."),
                new Entry("진행률","현재 받는 파일의 진행 상황","영상과 소리를 따로 받으면 진행률이 다시 시작될 수 있습니다. 합치기와 변환이 끝나면 완료로 표시됩니다."),
                new Entry("상세 · 중지","진행 중인 작업 확인하기","상세에서 작업 내용과 오류를 봅니다. 중지는 해당 작업을 멈추고, 전체 중지는 기다리는 작업도 취소합니다."),
                new Entry("일부 저장","어떤 파일이 빠졌는지 확인하기","목록에서 1/2개 저장은 두 편 중 한 편의 파일을 받았다는 뜻입니다. ‘상세’에서 빠진 자막·썸네일과 합치기 오류를 확인하세요. 정상적으로 저장된 파일은 남습니다."),
                new Entry("다시 시도 · 제거","실패하거나 중지한 작업 관리하기","다시 시도하면 같은 설정으로 작업을 다시 시작합니다. 제거는 대기열에서만 항목을 지웁니다."),
                new Entry("완료 항목 정리","목록에서 끝난 작업 치우기","저장한 파일과 다운로드 기록은 남습니다. 앱을 종료하면 대기열은 비워집니다.")),
            new Page("저장 위치와 기록","저장한 파일은 어디에 있나요?",
                "오른쪽 ‘다운로드 기록’ 탭에서 제목을 검색하고 해당 항목의 ‘폴더 열기’를 누르세요.",
                new Entry("저장 위치","다음 다운로드를 저장할 곳","처음에는 EXE 옆의 Downloads에 저장합니다. ‘기본 폴더로’를 누르면 이 위치로 돌아갑니다."),
                new Entry("포터블 이동","앱을 종료한 뒤 폴더 전체 복사하기","EXE와 Tools, Data, Downloads를 함께 옮기세요. Data에 설정과 기록이 있습니다. 다른 PC에서도 폴더 안의 경로는 자동으로 맞춰집니다."),
                new Entry("외부 저장 위치","외부 파일은 별도로 복사하기","이전 버전에서 받은 영상이나 포터블 폴더 밖에 저장한 파일은 원래 위치에 남습니다. 기록의 경로도 그대로입니다."),
                new Entry("폴더 열기","현재 폴더와 예전에 저장한 폴더 구분하기","왼쪽 버튼은 지금 선택한 폴더를 엽니다. 기록 옆 버튼은 그 파일을 저장했던 폴더를 엽니다."),
                new Entry("다운로드 기록","이전에 받은 영상과 음원 찾기","제목, 파일 이름, 폴더 경로, 날짜로 검색할 수 있습니다. 파일을 직접 옮기면 기록에는 원래 경로가 남습니다."),
                new Entry("중복 건너뛰기","이미 저장한 파일 확인하기","빠진 파일이 있거나 파일 크기가 0이면 다시 요청할 수 있습니다. 같은 주소와 설정으로 자막을 보완하면 기존 기록을 갱신합니다. 유튜브 외 주소는 파일명에 구분용 문자가 붙습니다."),
                new Entry("경로 확인 필요","폴더를 옮긴 뒤 파일이 열리지 않을 때","경로가 너무 길어도 기록은 보관합니다. 앱을 종료하고 포터블 폴더를 드라이브 맨 위처럼 짧은 경로로 옮겨 보세요."),
                new Entry("삭제 · 기록 비우기","기록만 지우기","검색 중에도 ‘기록 비우기’는 전체 목록에 적용됩니다. 실제 파일은 지워지지 않습니다. 기록을 삭제하거나 교체하기 직전의 사본은 Data의 history.jsonl.bak에 남습니다.")),
            new Page("업데이트와 문제 해결","다운로드가 갑자기 안 되나요?",
                "주소가 맞는지 확인한 뒤 ‘상세’에서 오류를 확인하세요. 사이트가 바뀌었다면 yt-dlp 업데이트가 도움이 됩니다.",
                new Entry("버전 확인","네 도구의 설치 버전과 최신 버전 비교하기","작업이 끝나면 상단 ‘업데이트’에서 ‘버전 확인’을 누르세요. ‘시작할 때 새 버전 확인’을 켜면 앱을 열 때 확인만 합니다. 설치는 직접 선택합니다."),
                new Entry("개별 · 전체 업데이트","필요한 도구만 고르거나 한꺼번에 설치하기","도구 옆 버튼은 해당 도구를, ‘전체 업데이트’는 새 버전이 있는 도구와 선택한 채널 변경을 적용합니다. VideoDock 앱 자체의 버전은 그대로입니다."),
                new Entry("yt-dlp 채널","사이트가 바뀌어 영상 정보를 못 가져올 때","평소에는 안정판(Stable)을 쓰세요. 최신 수정판(Nightly)은 변경 사항을 빨리 반영하지만 불안정할 수 있습니다. 원하는 채널을 고르고 ‘채널 변경’을 누르면 전환됩니다."),
                new Entry("Deno","유튜브 영상 정보를 읽는 데 필요한 스크립트 실행","yt-dlp를 바꿔도 자바스크립트 관련 오류가 계속되면 Deno에 새 버전이 있는지 확인하세요."),
                new Entry("FFmpeg · FFprobe","영상과 소리를 합치거나 파일 정보를 읽을 때","FFmpeg는 병합과 변환을 하고 FFprobe는 파일을 분석합니다. 함께 업데이트하는 것을 권장합니다. ‘함께 업데이트’를 끄면 개별 설치할 수 있습니다."),
                new Entry("이전 버전 복구","업데이트 후 문제가 생겼을 때 되돌리기","‘이전 버전 백업 유지’를 켜면 마지막 설치 직전의 도구를 한 번 복구할 수 있습니다. 여러 도구를 한꺼번에 바꿨다면 함께 복구합니다. 설정과 다운로드 기록은 유지됩니다."),
                new Entry("파일 검증 · 자동 복구","설치 실패 시 기존 도구 보호하기","받은 파일이 배포처의 SHA-256과 일치하는지 확인하고 도구를 실행해 봅니다. 백업 유지를 꺼도 교체에 실패하면 자동 복구합니다. 작업 중 앱이 강제로 종료되면 다시 실행하세요."),
                new Entry("로그인 · 접근 제한","브라우저에서 영상이 열리는지 확인","비공개 영상이나 로그인 필수 영상은 받지 못할 수 있습니다. 이 앱은 브라우저 로그인 정보를 사용하지 않습니다."),
                new Entry("자막 요청 제한(429)","나중에 자막만 다시 받기","영상이 저장됐으면 잠시 기다린 뒤 같은 주소를 넣고 ‘자막만 (SRT)’과 원하는 언어를 선택하세요. 별도 자막 파일로 저장되며 기존 영상에 자동으로 합쳐지지 않습니다.")),
            new Page("오류 리포트","나중에 오류를 분석하려면 어떻게 하나요?",
                "상단 ‘오류 리포트’에서 최근 200건을 확인하세요. 리포트는 포터블 폴더에만 저장되며 자동 전송되지 않습니다.",
                new Entry("자동 기록","실패한 작업과 일부만 저장된 작업 확인하기","발생 시각, 오류 유형, 사이트 종류, 당시 옵션과 도구 버전을 기록합니다. 영상 주소·제목, 파일 경로, 계정 정보와 작업 상세 원문은 제외합니다."),
                new Entry("폴더 열기","리포트 파일 찾기","‘오류 리포트’에서 ‘폴더 열기’를 누르세요. 첫 오류가 기록되면 EXE 옆 Data 폴더 안의 Reports 폴더에 VideoDock-errors.txt가 생깁니다."),
                new Entry("전체 복사","문제 분석 요청하기","내용을 확인한 뒤 복사해서 대화에 붙여넣거나 리포트 파일을 첨부하세요. 어떤 버튼을 눌렀는지, 예상한 결과가 무엇이었는지 적어 주세요. 영상 주소는 재현에 필요할 때 따로 알려 주세요."))
        };
        topics.ItemsSource=pages.Select(p=>p.Name).ToArray();
        topics.SelectionChanged+=delegate{Display();};
        topics.SelectedIndex=0;
        Get<Button>("HelpClose").Click+=delegate{Window.Close();};
        Window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;Window.Close();}};
        Window.Loaded+=delegate{topics.Focus();};
    }
    public void SetFormat(int selected){
        format=selected;
        if(topics.SelectedIndex==0)Display();
    }
    void Display(){
        int i=topics.SelectedIndex;if(i<0)return;
        var page=pages[i];
        Get<TextBlock>("HelpTitle").Text=page.Title;
        Get<TextBlock>("Summary").Text=page.Summary;
        if(i==0)for(int n=0;n<page.Items.Length;n++)page.Items[n].Selected=n==format;
        rows.ItemsSource=null;rows.ItemsSource=page.Items;
        reader.ScrollToTop();
        if(i==0 && format>0)Window.Dispatcher.BeginInvoke(new Action(()=>{
            if(topics.SelectedIndex!=0 || !Window.IsVisible)return;
            var selected=rows.ItemContainerGenerator.ContainerFromIndex(format) as FrameworkElement;
            if(selected!=null)selected.BringIntoView();
        }),System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
