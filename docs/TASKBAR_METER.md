# 작업표시줄에 PC 상태 — 조사와 설계

> 상태: **구현 (2026-12-01, v0.65.0)** — 결정은 `DECISIONS.md` M-83. 시안: 작업표시줄 PC 상태 시안(Artifact 캔버스).
> 관련 결정: M-13(보지 않을 때 부담 0), M-46(Homebase 창의 이 PC 실시간 화면), M-49(설정은 Homebase 창의 탭)

## 1. 요구

사용자: 지금 PC의 CPU·RAM·디스크·네트워크 상태를 **크게 눈에 띄지 않게** 시계 위나 작업표시줄에서 볼 수 있는 옵션.
Windows 11 기준, 되면 Windows 10까지. 모양(2줄·1줄·막대)은 옵션으로 모두. "Windows 업데이트로 막히면 그때 우리도 업데이트하면 되니 되는 방식으로."

## 2. 조사 (2026-12)

Windows에는 작업표시줄에 무언가를 더하는 **공식 API가 더 이상 없다**. 후보와 판단:

| 방법 | Win11 | Win10 | 판단 |
|---|---|---|---|
| DeskBand(`IDeskBand`, 작업표시줄 툴바) | ✕ | ○ | Windows 11은 지원하지 않고, 24H2에서 남아 있던 Windows 10 작업표시줄 코드까지 빠졌다. StartAllBack·ExplorerPatcher로 옛 작업표시줄을 되살린 경우만 동작 — 기각 |
| Windows 11 위젯 보드(Windows App SDK 1.2+) | ○ | ✕ | 작업표시줄이 아니라 Win+W로 여는 패널. MSIX 패키징 필요 — 요구와 다름 |
| 시계 글자 자체에 넣기(Windhawk "Taskbar Clock Customization") | ○ | – | explorer.exe에 DLL을 주입한다. 백신 오탐·Windows 업데이트마다 깨질 위험 — 배포물에 넣지 않음 |
| 알림 영역 아이콘에 숫자 그리기(`Shell_NotifyIcon`) | ○ | ○ | 유일한 공식 방법. 16px 아이콘 하나에 2~3자, Windows 11은 새 아이콘을 기본으로 숨김 영역에 둔다 — 보조안 |
| **작업표시줄 창의 자식 창**(`Shell_TrayWnd`) | ○ | ○ | TrafficMonitor가 Windows 11에서 몇 년째 쓰는 방식. 작업표시줄과 함께 움직이고 숨는다 — **채택** |
| 시계 위에 뜨는 항상 위 창 | ○ | ○ | 가장 단순. 최대화한 창의 구석을 가리므로 클릭 통과·전체 화면 때 숨김 — **선택 배치·대체 경로** |

출처:
[List of features removed in Windows 11](https://en.wikipedia.org/wiki/List_of_features_removed_in_Windows_11) ·
[Microsoft Q&A — 작업표시줄 툴바](https://learn.microsoft.com/en-us/answers/questions/2354544/taskbar-toolbar-missing-in-windows-11) ·
[DU Meter — Windows 11 작업표시줄 밴드](https://www.hageltech.com/blog/2024/11/14/startallback-brings-du-meter-taskbar-band-to-windows-11.html) ·
[Windows 위젯](https://learn.microsoft.com/windows/apps/design/widgets) ·
[Windhawk 시계 모드(Neowin)](https://www.neowin.net/news/this-windows-11-mod-lets-you-have-cpu-ram-network-usage-weather-and-more-on-taskbar-clock/) ·
[TrafficMonitor `Win11TaskbarDlg.cpp`](https://github.com/zhongyang219/TrafficMonitor/blob/master/TrafficMonitor/Win11TaskbarDlg.cpp) ·
[Raymond Chen — 프로세스 사이의 부모·자식 창](https://devblogs.microsoft.com/oldnewthing/20130412-00/?p=4683)

이 PC(Windows 11 빌드 26300)에서 확인한 것: `Shell_TrayWnd` 아래에 `TrayNotifyWnd`(알림 영역, 1523~1920), `Start`(519~564),
XAML 작업표시줄의 `Windows.UI.Composition.DesktopWindowContentBridge`가 있고, 작업표시줄은 PerMonitorV2다.
`MSTaskSwWClass`(529px)는 실제 앱 단추 범위를 나타내지 않는다(단추는 1401까지).

## 3. 설계

**두 배치.**
- **작업표시줄 안**(기본): 트레이가 `Shell_TrayWnd`의 자식 창을 만들어 알림 영역 왼쪽 4px에 둔다. 작업표시줄 자동 숨김·전체 화면·
  항상 위 순서는 작업표시줄이 알아서 한다. 끌면 왼쪽으로 옮겨지고(사용자별 offset, DIP), 오른쪽 클릭 메뉴로 처음 자리로.
- **시계 위에 띄우기**: 작업 영역 오른쪽 아래 구석의 반투명·클릭 통과·항상 위 창. 전체 화면 앱이면 숨긴다: `SHQueryUserNotificationState`가 D3D 전체 화면·프레젠테이션 모드면 바로, "바쁨"(QUNS_BUSY)이면 앞에 있는 창이 주 모니터를 작업표시줄까지 다 덮을 때만(바탕화면·작업표시줄 창 제외). 원격 데스크톱 세션은 전체 화면 창이 없어도 "바쁨"을 돌려줘 미터가 계속 숨었다(v0.65.3).

- **바탕화면에 두기**(v0.73.0, M-98): 바탕화면 배경을 그리는 창(`WorkerW`)의 자식 창으로, 주 모니터 오른쪽 아래·아이콘 아래에
  배경화면처럼 둔다. 클릭은 받지 않는다(아이콘 목록이 위에 있음). 배경 창을 못 찾으면 시계 위로 물러난다(1분마다 다시 시도).
  자리는 설정의 [위치 옮기기]로 잠시 띄워 끌어 놓는다(v0.74.0, M-99) — 모니터(v0.74.2부터 이름이 아니라 모니터 고유 경로로 찾음)와 그 모니터 안 비율로 저장. 방향키·Enter·Esc로도 된다.

**작업표시줄 안에 못 있을 때는 시계 위로** 물러나고, 설정 화면이 이유를 적는다: 작업표시줄이 화면 옆(세로), 작업표시줄을 못 찾음,
Windows가 자식 창을 거부함(1분 뒤 다시), **빈자리가 없음**. Windows 11 가운데 정렬에서는 앱 단추 무리가 가운데라
단추 끝 = 작업표시줄 폭 − `Start`의 왼쪽이다. 미터가 그 사이에 들어가지 않으면 단추를 덮고 클릭을 가로채는 대신 시계 위로 간다.
왼쪽 정렬과 Windows 10은 단추 끝을 알 수 없어 단추가 많으면 겹칠 수 있다(끌어서 옮김).

**스레드.** 다른 프로세스 창의 자식이면 두 스레드의 입력 큐가 묶여, 한쪽이 멈추면 다른 쪽도 멈출 수 있다. 그래서 미터는
**전용 STA 스레드**(Win32 메시지 루프, PerMonitorV2)에서 돌고, 이 스레드는 수치를 읽고 그리기만 한다. WPF 스레드에는
`BeginInvoke`로만 넘기고 기다리지 않는다. 창 프로시저의 예외는 모두 잡는다(네이티브로 넘어가면 프로세스가 끝남).

**그리기.** GDI+로 32비트 DIB에 그리고 `UpdateLayeredWindow`로 보인다(픽셀마다 투명도). 레이어드 **자식** 창은 Windows 8 이상
선언이 있어야 해서 Tray에 `app.manifest`(supportedOS 8·8.1·10, `asInvoker` 그대로, DPI 설정 없음)를 넣었다.
배경은 알파 1로 채워 보이지 않지만 마우스를 받는다. 폭은 값이 가질 수 있는 가장 넓은 글(`100%`, `888 MB/s`)로 정해
숫자가 바뀌어도 미터가 움직이지 않는다. 글자색은 작업표시줄 테마(`SystemUsesLightTheme`)를 따른다.

**수치.** 트레이가 직접, 1초마다 이 PC 합계만 읽는다(Agent의 프로세스별 샘플러는 켜지 않음 — M-13).

| 항목 | 출처 | 비고 |
|---|---|---|
| CPU | `GetSystemTimes` 차이 | |
| 메모리 | `GlobalMemoryStatusEx` | |
| 디스크 | PDH `\PhysicalDisk(*)\% Idle Time`(영어 이름) | 가장 바쁜 디스크의 활동 시간 = 100 − 유휴. 작업 관리자의 디스크별 값과 같다 |
| GPU | `WindowsGpuReader`(가장 바쁜 어댑터) | 켰을 때만 만들고 끄면 놓는다(카운터가 가장 무거움). 기본 꺼짐 |
| 네트워크 | `GetIfTable2`(30초마다 어댑터 고르기) + `GetIfEntry2`(매초) | 필터 모듈이 아닌·하드웨어·켜진 이더넷·Wi-Fi만, 휴대폰 실시간 화면과 같은 이름 규칙. `NetworkInterface`는 1회 약 24ms라 쓰지 않음 |

측정(이 PC, 12코어): 미리 보기 프로세스가 한 코어의 약 **2ms/초**(PC 전체의 0.02%), 비공유 메모리 23~30MB(WPF 프로세스 전체).

**모양.** 2줄(위 %, 아래 네트워크) · 1줄(네트워크는 `85K`처럼 짧게) · 미니 막대(퍼센트는 막대, 네트워크는 숫자).
90% 이상은 주황(끌 수 있음). Windows 10 작은 단추(높이 36 DIP 미만)는 글자 11px.

**조작.** 클릭 → Homebase 창의 이 PC 화면. 마우스를 올리면 0.45초 뒤 자세한 카드(메모리 사용량, 가장 바쁜 디스크 등).
오른쪽 클릭 → 표시 항목·모양·배치·위치 처음대로·설정·숨기기. 설정 › 작업표시줄, 트레이 메뉴 "작업표시줄에 PC 상태 표시".
설정은 사용자별 `%LOCALAPPDATA%\Homebase\taskbar-meter.json`, 기본 꺼짐, 관리자 권한 없이 바로 적용.

**복구.** explorer가 다시 시작되면 `TaskbarCreated` 메시지와 매초 확인으로 새 작업표시줄에 다시 붙는다. 창 프로시저 오류가
20번 쌓이면 미터만 멈춘다(트레이는 계속).

## 4. 시험

- 단위: 숫자 형식·위치 계산·설정 저장·그리기 크기(`TaskbarMeterTests`), 가장 바쁜 디스크·실제 읽기(`SystemMeterSamplerTests`).
- 이 PC 실제 화면: `Homebase.Tray.exe --preview-taskbar-meter [--shape two|one|bars] [--items …] [--show-card]`로 띄우고
  `PrintWindow(PW_RENDERFULLCONTENT)`로 작업표시줄을 찍어 확인. 앱 단추가 많은 상태에서 2줄은 시계 위로(빈자리 없음), 막대 3개는 단추와
  알림 영역 사이에 들어감을 확인했다.
- 손 확인(사용자, 2026-12-01): 막대 모양을 작업표시줄에 두고 마우스 올림 카드·끌기·오른쪽 클릭 메뉴가 동작함.
- 못 한 것: Windows 10 실기, 밝은 테마, 125%·150% 배율.

## 5. 남은 일

`BACKLOG.md` "작업표시줄 PC 상태 M-83 이후".
