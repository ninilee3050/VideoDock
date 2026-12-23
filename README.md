# VideoDock 2.1

Windows 64비트용 영상·음원 다운로드 앱입니다. 한국어 화면에서 주소를 붙여넣고 저장 형식과 폴더를 고르면 됩니다.

**[VideoDock-2.1.exe 받기](https://github.com/ninilee3050/VideoDock/releases/download/v2.1/VideoDock-2.1.exe)** · [릴리스와 파일 정보](https://github.com/ninilee3050/VideoDock/releases/tag/v2.1)

## 실행하기

1. GitHub에 로그인한 뒤 위 링크에서 실행 파일 하나를 받습니다.
2. 파일을 실행합니다. 처음 열 때 필요한 도구를 사용자 폴더에 풉니다.
3. 주소를 한 줄에 하나씩 붙여넣습니다. 일반 영상은 MP4, 소리만 필요하면 MP3를 선택합니다.
4. 저장 위치를 확인하고 **다운로드 시작**을 누릅니다.

**F1** 또는 오른쪽 위 **도움말**을 누르면 형식별 차이와 설정 예시를 확인할 수 있습니다.

![저장 형식별 용도를 비교하는 도움말 창](docs/formats.png)

## 지원 기능

- 개별 영상, 재생목록, 유튜브 채널을 처리합니다. 게시일과 수량을 제한하거나 쇼츠와 지난 방송을 포함할 수 있습니다.
- MP4, 원본 형식, MP3, WAV, FLAC, M4A, SRT 자막, JPG 썸네일 중 하나를 고릅니다.
- 구간 지정, 자막 삽입, 미리보기, 대기열, 최대 4개 주소 동시 처리, 기록 검색과 중복 방지를 지원합니다.
- **업데이트**에서 yt-dlp 안정판과 최신 수정판을 전환할 수 있습니다. VideoDock 자체를 교체하려면 Releases에서 EXE를 받습니다.

다운로드 권한이 있는 콘텐츠에 사용하세요. 사이트 변경이나 로그인 요구에 따라 일부 주소는 처리되지 않을 수 있습니다.

## 설정과 기록

같은 Windows 계정에서는 2.0과 2.1이 `%LOCALAPPDATA%\VideoDock`을 공유합니다. 설정은 `settings.json`, 다운로드 기록은 `history.jsonl`에 있습니다. 이 저장소에는 개인 설정, 기록, 내려받은 영상이 포함되지 않습니다. 다른 PC에서는 이 파일들을 별도로 옮겨야 합니다.

## 소스에서 다시 빌드하기

Windows x64에서 .NET Framework 4.8의 C# 컴파일러와 WPF를 사용합니다. 소스의 `src/` 폴더에는 C# 코드와 XAML, 아이콘, 번들 목록이 들어 있습니다.

1. 저장소를 복제하거나 소스 ZIP을 풀고 v2.1 릴리스의 원본 `VideoDock-2.1.exe`를 `build.ps1` 옆에 둡니다.
2. 해당 폴더에서 PowerShell로 다음 명령을 실행합니다.

```powershell
.\build.ps1
```

스크립트는 최초 빌드 시 릴리스 EXE와 내장 도구 묶음의 SHA-256을 검증하고 묶음을 추출합니다. 이후 빌드는 검증된 묶음을 재사용합니다. 결과는 `build\VideoDock-2.1.exe`에 생성됩니다. 원본을 다른 곳에 두었다면 `-ReleaseExe` 인수로 경로를 지정할 수 있습니다. 재빌드한 파일의 해시는 컴파일 시점 등에 따라 달라질 수 있습니다.

## 배포 파일 확인

원본 EXE의 SHA-256은 `FD2FC4B9E52D01768859F15C0F30CB6C3C7E33E4729598128B3C56AE385EEB7C`입니다.

```powershell
Get-FileHash .\VideoDock-2.1.exe -Algorithm SHA256
```

포함된 yt-dlp, Deno, FFmpeg와 FFprobe의 배포처 및 라이선스는 [출처](notices/Sources.txt)와 [고지 파일](notices/)에서 확인할 수 있습니다.
