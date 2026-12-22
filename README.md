# B01PDF

**B01PDF**는 Windows용 PDF 뷰어 및 페이지 편집 프로그램입니다. C#·WPF로 개발했으며 PDFium 엔진을 사용합니다.

[최신 버전 다운로드](https://github.com/be0-1/b01-pdf/releases/latest) · [전체 릴리스](https://github.com/be0-1/b01-pdf/releases) · [문제 신고](https://github.com/be0-1/b01-pdf/issues)

## 실행 화면

![B01PDF 실행 화면](assets/preview.png)

## 설치

1. [최신 릴리스](https://github.com/be0-1/b01-pdf/releases/latest)에서 Windows 설치 파일을 다운로드합니다.
2. ZIP 파일을 압축 해제한 뒤 `B01PDF-Setup.exe`를 실행합니다.
3. 설치 후 B01PDF를 실행하고 PDF 파일을 열거나 창에 끌어 놓습니다.

Windows 10/11 64비트용입니다. .NET 런타임과 PDFium을 프로그램에 포함하여 별도 런타임 설치가 필요하지 않습니다. 기본 설치 위치는 `C:\Program Files\B01PDF`이며 설치에는 관리자 권한이 필요합니다.

## 주요 기능

### PDF 열람

- 한 페이지, 두 페이지, 연속 스크롤 보기
- 페이지 맞춤, 너비 맞춤, 확대·축소
- 창 크기 변경 시 기존 이미지로 즉시 크기를 조절하고 이후 고해상도 렌더링
- 썸네일 사이드바 및 크기 조절, 사이드바 너비에 따른 최대 2열 보기
- 암호가 설정된 PDF 열기
- 파일 끌어 놓기와 명령줄 파일 열기
- 다크·라이트 테마와 한국어·영어 지원
- 원본과 선명하게 보기 필터, 마지막 열람 위치 기억

### PDF 편집

상단 **PDF 편집** 버튼에서 다음 작업을 할 수 있습니다.

- 빈 페이지 삽입
- 다른 PDF의 페이지 가져오기
- 페이지 삭제 및 순서 변경
- 썸네일 드래그로 원하는 위치에 삽입
- 썸네일 크기 조절

편집 창의 **저장**은 열린 문서에 변경 사항을 적용합니다. 실제 파일 저장은 메인 화면에서 저장 또는 다른 이름으로 저장을 선택하거나, 종료 시 저장을 선택했을 때 수행됩니다. 편집 창에서 **취소**하면 해당 창에서 작업한 변경 사항을 되돌립니다.

### 메모

PDF 페이지에서 마우스 오른쪽 버튼을 눌러 메모를 추가할 수 있습니다. 메모 내용 수정·삭제 및 아이콘에 마우스를 올려 내용 확인을 지원합니다. 설정에서 메모 아이콘을 숨길 수도 있습니다.

메모는 PDF 표준 텍스트 주석으로 저장됩니다.

### 인쇄 및 저장

- Windows 인쇄 대화상자를 통한 프린터 선택과 페이지 범위 지정
- Microsoft Print to PDF 등 설치된 가상 프린터 지원
- 저장·인쇄 진행 상태 표시
- 작업 중 ESC를 눌러 취소
- 미저장 변경이 있을 때 저장, 저장하지 않음, 취소 선택

저장 진행률은 원본 파일 크기를 기준으로 추정하며 기록된 파일 용량을 함께 표시합니다. 인쇄 진행률은 페이지 준비 및 Windows 인쇄 대기열 전송을 기준으로 합니다.

## 기본 단축키

설정 메뉴에서 단축키를 변경하거나 기본값으로 복원할 수 있습니다.

- PDF 열기 — `Ctrl+O`
- 저장 — `Ctrl+S`
- 다른 이름으로 저장 — `Ctrl+Shift+S`
- 인쇄 — `Ctrl+P`
- 페이지 맞춤 — `Ctrl+0`
- 너비 맞춤 — `Ctrl+9`
- 100%, 200%, 300% 확대 — `Ctrl+1`, `Ctrl+2`, `Ctrl+3`
- 확대·축소 — `Ctrl++`, `Ctrl+-`
- 보기 방식 변경 — `Alt+1`, `Alt+2`, `Alt+3`
- 사이드바 표시·숨기기 — `F9`
- 설정 — `Ctrl+,`
- 첫 페이지·마지막 페이지 — `Home`, `End`
- 이전·다음 페이지 — `Page Up`, `Page Down`
- 저장·인쇄 취소 — `Esc`
- 종료 — `Ctrl+Q`

## 설정과 업데이트

2.0.00부터 프로그램 설정은 사용자별 `%LOCALAPPDATA%\B01PDF\settings.json`에 저장됩니다. 기존 WPF 포터블 설정 파일이 있으면 처음 실행할 때 읽어옵니다. 1.x Python 버전의 `settings.ini`는 보존되며 현재 WPF 버전에는 새 설정 체계가 적용됩니다.

설정의 **업데이트 확인**에서 GitHub 최신 릴리스를 열 수 있습니다.

## 빌드

.NET 10 SDK, Windows x64 환경이 필요합니다.

```powershell
pwsh -File wpf/scripts/prepare-pdfium.ps1
dotnet publish wpf/src/B01PDF.csproj -c Release -o wpf/dist/B01PDF
```

설치 파일은 Inno Setup 6로 `wpf/installer/B01PDF.iss`를 컴파일하여 생성합니다. 현재 WPF 소스는 `wpf/src`에 있으며, 1.x Python 구현은 기존 소스와 이전 릴리스 태그에서 확인할 수 있습니다.

## 라이선스

프로젝트의 소스 코드는 [MIT 라이선스](LICENSE)로 제공됩니다. PDFium과 .NET 구성 요소의 라이선스는 [서드파티 소프트웨어 안내](THIRD_PARTY.md)를 참조하세요.
