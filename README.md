<p align="center">
  <img src="docs/assets/og.png" width="900" alt="Homebase — 집을 비워도, PC의 불빛이 보입니다">
</p>

<p align="center">
  <a href="https://github.com/jeiel85/homebase/actions"><img src="https://img.shields.io/github/actions/workflow/status/jeiel85/homebase/release.yml?style=flat-square&logo=github&label=release" alt="Release"></a>
  <a href="https://github.com/jeiel85/homebase/blob/main/LICENSE"><img src="https://img.shields.io/github/license/jeiel85/homebase?style=flat-square" alt="License"></a>
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet" alt=".NET"></a>
  <a href="https://github.com/jeiel85/homebase/issues"><img src="https://img.shields.io/github/issues-raw/jeiel85/homebase?style=flat-square&logo=github" alt="Issues"></a>
</p>

<p align="center">
  <b>Homebase</b> &mdash; 자리를 비워도 내 Windows PC 여러 대를 Android 앱에서 1초마다 보고, 경보·부팅·Windows 알림을 종단 암호화 푸시로 받는 개인용 모니터링입니다.<br>
  Claude Code·Codex 세션이 입력을 기다리거나 일을 마치면 휴대폰이 알려 주고, Claude Code의 권한 요청은 알림에서 바로 허용·거부합니다.<br>
  인터넷에 포트를 열지 않습니다. 휴대폰 앱은 같은 LAN(TLS)이나 Tailscale로 PC에 직접 연결하고, 푸시는 outbound HTTPS입니다. Telegram 봇은 선택해서 쓰는 대체 채널입니다.
</p>

<p align="center">
  <a href="https://jeiel85.github.io/homebase/">홈페이지</a> •
  <a href="#-기능">기능</a> •
  <a href="#-시작하기">시작하기</a> •
  <a href="#-휴대폰-앱-homebase-mobile">휴대폰 앱</a> •
  <a href="#-telegram-명령어-선택">Telegram 명령어</a> •
  <a href="#%EF%B8%8F-아키텍처">아키텍처</a> •
  <a href="#-프로젝트-구조">프로젝트 구조</a>
</p>

---

## ✨ 기능

| | 기능 | 설명 |
|---|---|---|
| 📱 | **휴대폰 실시간 모니터링** | 여러 PC를 QR로 등록하고 CPU·RAM·GPU(부하·VRAM·온도·전력)·드라이브 여유 공간·CPU 온도·인터넷 핑, 열린 창과 창(프로세스)별 CPU·RAM·I/O·네트워크를 1초마다 확인 (Android 8.0+) |
| 🤖 | **AI 코딩 세션** | Claude Code·Codex 세션이 작업 중·입력 대기·쉬는 중인지, 무엇을 기다리는지, 모델·컨텍스트 사용량까지 표시. 자리를 비운 동안 세션이 입력을 기다리거나 1분 넘게 하던 작업을 마치면 알림 |
| ✅ | **휴대폰에서 권한 허용/거부** | Claude Code의 권한 요청(명령 실행·파일 수정 등)이 알림으로 오고 **허용 / 거부** 버튼으로 답함. PC로 돌아오거나 10분 안에 답이 없으면 PC에서 평소처럼 물음 (켜야 동작). 다른 PC의 소개로 자동 연결된 휴대폰은 그 PC의 QR을 한 번 찍어야 답할 수 있음 |
| 📲 | **종단 암호화 푸시** | 감시 경보·부팅·Windows 알림을 UnifiedPush(ntfy)로 휴대폰 키에 암호화(RFC 8291)해 전송. 푸시 서버는 암호문만 봄 |
| 🔔 | **Windows 알림 전달** | PC의 Windows 알림을 휴대폰으로(기본 켜짐). 1Password·Bitwarden 등은 항상 차단, 비밀번호·OTP·토큰은 마스킹, 같은 앱 알림은 묶음 |
| 🗂️ | **알림 정리** | Android 알림 창에서 Homebase 한 묶음으로 접고, 종류·앱별 우선순위(긴급·보통·조용히·센터에만), PC마다 색 배지, 30일 보관 알림 센터 |
| 🔗 | **기기 그룹** | 휴대폰이든 PC든 한 번 연결하면 그룹의 모든 PC·휴대폰이 서로 연결. 별칭("작업실 PC")은 그룹 전체에 같이 보임 |
| 📁 | **파일 주고받기** | 휴대폰 공유 메뉴에서 사진·파일을 PC로(다운로드\Homebase, 사진 한 장은 클립보드에도), PC 트레이에서 휴대폰(갤러리·Download)·다른 PC로. 4MB 조각으로 이어 보내기, 종단 암호화, 받은 파일은 Windows가 인터넷 파일로 경고 |
| 📋 | **클립보드 보내기** | 복사한 텍스트를 PC 트레이 메뉴나 휴대폰 공유 메뉴·빠른 설정 타일로 그룹의 다른 기기에 보내면 받는 쪽 클립보드에 바로 들어감. 그 기기만 여는 키로 종단 암호화, 비밀번호 관리자가 복사한 내용은 묻고 보냄. 공유 메뉴의 PC 바로가기로 확인 없이 바로 보내기(선택), PC는 바로 받은 것 중 정한 사이트의 링크만 클립보드에 넣기 |
| 📊 | **작업표시줄에 PC 상태** | CPU·메모리·디스크·GPU·네트워크를 작업표시줄 알림 영역 왼쪽에 작게(2줄·1줄·막대). 1초마다 이 PC 합계만 읽어 가볍고, 누르면 Homebase의 이 PC 화면. 자리가 없으면 시계 위에 띄움 (Windows 10·11, 설정 › 작업표시줄) |
| 🖥️ | **PC 기기 허브** | 트레이 아이콘을 누르면 열리는 Homebase 창(기기·알림 센터·설정 탭)에서 연결한 다른 PC를 실시간으로, 휴대폰은 배터리·네트워크 등 마지막 보고를 확인 |
| 👁️ | **감시·경보** | 프로세스·서비스·HTTP·포트·Windows 이벤트 로그 감시, 부팅 알림, 로컬 AI(Ollama) 점검 조언 |
| 🛡️ | **인터넷에 열지 않음** | 같은 LAN(TLS·인증서 지문 고정)이나 Tailscale로만 연결하고, 되는 경로를 앱이 알아서 고름 |
| ⬆️ | **자동 업데이트** | PC는 개발자의 서명이 있는 새 버전만 설치. 휴대폰 GitHub판은 앱을 쓰지 않는 동안 확인 없이 설치(Android 12+), Play판은 새 버전을 알리고 Play 스토어로 안내 |
| 💬 | **Telegram (선택)** | 푸시를 받을 휴대폰이 없거나 전송이 실패한 경보만 Telegram으로. `/status`·`/mute 1h` 같은 명령어도 그대로 |

## 🚀 시작하기

### 사전 요구사항

- **PC**: Windows 10/11 (버전 1809 이상). 설치 파일에 .NET 런타임이 들어 있어 **별도 런타임 설치는 필요 없습니다**
- **휴대폰**: Android 8.0 이상. 푸시 알림을 받으려면 UnifiedPush 배포자 앱 [ntfy](https://ntfy.sh/)(무료, 계정 없음)를 Play 스토어나 F-Droid에서 설치하세요
- **Telegram은 필요 없습니다.** 대체 채널이나 봇 명령어를 쓰고 싶을 때만 [BotFather](https://t.me/BotFather) 봇 토큰을 준비하세요([아래](#telegram-대체-채널-선택))

### 1. PC에 설치 — 어느 파일을 받나요?

[**최신 릴리스**](https://github.com/jeiel85/homebase/releases/latest)에서 상황에 맞는 파일 하나만 받으세요.

| 파일 | 이럴 때 받으세요 |
|---|---|
| **`Homebase-Setup.exe`** | ⭐ **대부분 이것 하나면 됩니다.** 더블클릭하면 마법사가 서비스와 트레이를 설치합니다(Telegram은 묻지 않음) |
| `Homebase-Setup.zip` | 마법사 없이 수동 설치. 압축을 풀고 **관리자** PowerShell에서 `.\setup.ps1` 실행(Telegram 봇 토큰을 물으면 Enter로 건너뜁니다) |
| `bootstrap.ps1` | 명령 한 줄 설치 (아래 방법 B) |

**방법 A — 설치 마법사 (권장)**

1. `Homebase-Setup.exe`를 받아 더블클릭
2. **Windows SmartScreen** 경고("Windows의 PC 보호")가 뜨면 → **추가 정보** → **실행**을 누르세요. 서명되지 않은 개인용 앱이라 표시되는 정상 경고입니다
3. 설치가 끝나면 트레이에 Homebase 아이콘이 생기고 처음 설정 창이 열립니다. "필수" 칸의 감시 서비스가 "실행 중"이면 PC 쪽 준비는 끝이고,
   같은 칸의 **휴대폰 연결하기**로 아래 2단계를 이어 갈 수 있습니다. 텔레그램은 "선택" 칸에 있어 비워 둬도 됩니다

**방법 B — 한 줄 설치**

**관리자 권한** PowerShell에서:

```powershell
irm https://github.com/jeiel85/homebase/releases/latest/download/bootstrap.ps1 | iex
```

> 설치 중 Telegram 봇 토큰을 물으면 Enter로 건너뛰세요. Telegram은 나중에 트레이에서 언제든 더할 수 있습니다([아래](#telegram-대체-채널-선택)).

### 2. 휴대폰 연결

1. 휴대폰에 앱을 설치합니다. [최신 릴리스](https://github.com/jeiel85/homebase/releases/latest)의 `Homebase-Mobile.apk`(GitHub판)를 휴대폰에서 받아 설치하세요. Google Play판은 테스트 트랙에서 준비 중입니다
2. PC 트레이 아이콘을 눌러 Homebase 창을 열고 **설정** 탭 → **휴대폰** → 쓸 경로를 고르고(기본: 전부) **ENABLE**과 관리자 승인
3. 화면에 뜬 QR을 앱의 **기기 추가**로 스캔합니다. 앱이 아직 없으면 휴대폰 기본 카메라로 찍어도 설치 안내 페이지가 열리고, 설치 후 **앱에서 열기**로 연결이 이어집니다
4. 다른 PC도 같은 방법으로 연결하면, 몇 분 안에 그룹의 모든 PC·휴대폰이 서로 연결됩니다

자세한 연결 경로·푸시 설정·알림 동작은 아래 [휴대폰 앱](#-휴대폰-앱-homebase-mobile)을 참고하세요.

### Telegram 대체 채널 (선택)

푸시를 받을 휴대폰이 없거나 전송이 실패한 경보를 Telegram으로도 받고 싶을 때만 설정합니다. Windows 알림은 기본으로 Telegram에 보내지 않습니다(평문 클라우드).

1. [BotFather](https://t.me/BotFather)에서 봇을 만들어 봇 토큰을 받습니다
2. 트레이 아이콘 우클릭 → **처음 설정 다시 보기**의 **텔레그램 연결하기**, 또는 Homebase 창 **설정** 탭의 Telegram 영역에 토큰과 chat ID를 넣습니다
3. Telegram에서 봇에게 `/ping`을 보내 응답을 확인합니다

> **chat ID를 모르나요?** 봇에게 아무 메시지나 보낸 뒤 `https://api.telegram.org/bot<봇토큰>/getUpdates`를 열어 `chat.id` 값을 확인하세요.
> 그룹 채팅(음수 ID)을 쓰면 그룹에 있는 누구나 명령을 보낼 수 있습니다. 설정 파일의 `telegram.allowedUserIds`에 허용할 사용자 ID를 적으면 그 사람만 됩니다.

### 로컬 AI 조언 (선택)

Ollama를 설치한 뒤 Homebase **설정 → AI 조언**에서 준비합니다.

1. 이미 받아 둔 모델이 있으면 **설치된 모델 선택**에서 고르고 **저장**합니다(Windows 관리자 승인 필요).
2. 설치된 모델이 없으면 위에서 모델 이름(예: `qwen3.5:4b`, `exaone3.5:2.4b`)을 입력하고 **모델 받기**를 누릅니다. 앱 안에서 진행률을 확인하거나 취소할 수 있으며, 완료되면 목록이 자동 갱신됩니다.
3. 모델을 저장하면 **조언 받기**로 현재 PC 상태에 대한 조언을 받을 수 있습니다. Qwen은 요청할 때 자동으로 불러오므로 따로 실행해 둘 필요가 없습니다.

### 직접 빌드

[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)가 필요합니다.

```powershell
dotnet build LocalOpsBot.sln
```

### 릴리스

`CHANGELOG.md`에 `## vX.Y.Z` 절을 더한 PR을 머지하고 그 커밋에 태그 `vX.Y.Z`를 올리면 두 워크플로가 돕니다.

- **`release.yml`** — PC 설치 파일과 GitHub판 휴대폰 APK·`update.json`을 GitHub 릴리스 **초안**으로 만듭니다.
  키가 있는 PC에서 `scripts/sign-release.ps1 -Tag vX.Y.Z`로 서명해야 공개됩니다([docs/UPDATE_SIGNING.md](docs/UPDATE_SIGNING.md)).
- **`play-release.yml`** — Play판 AAB를 빌드해 Google Play **내부 테스트와 비공개 테스트(alpha)**에 올립니다.
  승인 단계 없이 바로 돌고, 업로드 키 지문이 다르면 올리기 전에 멈춥니다.
  production에는 올리지 않습니다. 한국어 출시 노트는 `mobile/play-notes/X.Y.Z.ko.txt`(선택)로 넣습니다.

Play 업로드는 이 워크플로가 기본이며 로컬에서 따로 올리지 않습니다(이중 업로드 방지). 자세한 내용과 CI를 못 쓸 때의
로컬 절차는 [docs/PLAY_RELEASE.md](docs/PLAY_RELEASE.md)에 있습니다.

## 🤖 Telegram 명령어 (선택)

Telegram 봇을 연결했을 때 쓸 수 있는 명령어입니다.

| 명령어 | 설명 |
|---|---|
| `/ping` | 봇 상태 확인 |
| `/help` | 사용 가능한 명령어 표시 |
| `/status` | 전체 PC 상태 (CPU, RAM, 디스크, 네트워크) |
| `/uptime` | 시스템 가동 시간 |
| `/disk` | 드라이브별 디스크 사용량 |
| `/process` | 감시 중인 프로세스 상태 |
| `/services` | Windows 서비스 상태 |
| `/events` | 최근 Windows 이벤트 로그 |
| `/alerts` | 최근 알림 이력 |
| `/mute 1h` | 일정 시간 동안 알림 음소거 |
| `/unmute` | 알림 다시 활성화 |
| `/diagnostics` | 에이전트 자체 진단 |

## 📱 휴대폰 앱 (Homebase Mobile)

PC에서 에이전트로 돌리는 작업을 휴대폰에서 실시간으로 지켜봅니다. 집·회사·노트북 PC를 여러 대 등록하고 목록에서 골라 들어가면
그 PC의 **열린 창 목록**(Chrome은 창마다 활성 탭 제목), **창(프로세스)별 CPU·RAM·I/O·네트워크**, **GPU(부하·VRAM·온도·전력)·드라이브 여유 공간·CPU 온도·인터넷 핑**, **Claude Code·Codex 세션**(작업 중·입력 대기·쉬는 중, 기다리는 이유, 모델, 컨텍스트 사용량, 마지막 도구, PR — Claude 세션은 "Claude에서 열기"로 그 세션에 바로 입력)이 1초마다 갱신됩니다. PC를 비운 동안 세션이 승인·답을 기다리거나 1분 넘게 하던 작업을 마치면 휴대폰에 알림이 옵니다. 설정 › 휴대폰 탭에서 "AI 세션 승인"을 켜면 Claude Code의 권한 요청(명령 실행·파일 수정 등)에 휴대폰 알림의 허용/거부로 답할 수 있습니다(잠금 해제 필요, PC로 돌아오거나 10분 안에 답이 없으면 PC에서 평소처럼 묻습니다).

- **연결 (밖에서는 Tailscale)**: QR 한 장에 PC로 가는 경로가 모두 들어 있고, 앱이 휴대폰의 현재 네트워크를 보고 알아서 고릅니다.
  1. **같은 Wi-Fi·유선(LAN)**: 가장 빠릅니다. PC의 사설 주소로 TLS 연결하며, 앱은 QR에 담긴 PC 인증서 지문만 신뢰합니다.
     Windows가 그 네트워크를 **개인(Private)** 으로 분류해야 열립니다(공용이면 Connect Phone… 창이 알려 줍니다).
  2. **[Tailscale](https://tailscale.com/)**: PC와 휴대폰이 같은 tailnet에 있으면 어디서든 직접 연결합니다. **같은 Wi-Fi 밖에서 연결하는 유일한 경로**이므로,
     밖에서 보려면 휴대폰의 Tailscale을 켜 두세요(Android는 VPN을 하나만 켤 수 있어, 다른 VPN 앱과는 함께 쓰지 못합니다).
  어느 경로든 인증은 같은 페어링 토큰(Bearer)이고, 앱 상세 화면 위쪽에 지금 붙은 경로(LAN/Tailscale)가 표시됩니다.
  예전의 Cloudflare Tunnel 경로는 v0.67.0에서 없앴습니다(인터넷에 API를 열지 않기 위해, [M-87](DECISIONS.md)). 푸시 알림은 경로와 상관없이 그대로 옵니다.
- **가벼움**: 휴대폰이 상세 화면을 보고 있을 때만 수집합니다. 보지 않을 때 추가 부하는 사실상 0입니다.
  - GPU는 Windows가 주는 값(작업 관리자와 같은 출처)으로 읽어 제조사와 상관없고 커널 드라이버가 필요 없습니다. NVIDIA 카드는 보는 동안 `nvidia-smi`로 전력·클럭을 더 읽는데, 노트북에서는 그동안 외장 GPU가 절전에 들지 못합니다. 설정 파일의 `mobile.nvidiaSmi`를 `false`로 하면 `nvidia-smi`를 쓰지 않습니다(그 카드도 Windows가 주는 값만 보입니다).
  - 인터넷 핑은 보는 동안 2초마다 `1.1.1.1`로 보냅니다. 설정 파일의 `mobile.pingHost`로 바꾸거나 `""`로 끌 수 있습니다.
- **설치**: [최신 릴리스](https://github.com/jeiel85/homebase/releases/latest)의 `Homebase-Mobile.apk`를 휴대폰에서 받아 설치합니다. 이후 업데이트는 앱이 하루 한 번 확인하고, 앱을 쓰지 않는 동안 확인 없이 설치합니다(Android 12 이상, 처음 한 번은 확인을 물을 수 있음 — 설정 "새 버전 자동 설치"로 끌 수 있음).
  Google Play판도 준비 중입니다(현재 테스트 트랙). Play판은 Play 스토어가 업데이트합니다. 앱은 Play에 새 버전이 있는지만 확인해 알림·배너로 알리고, 누르면 Play 스토어의 Homebase 페이지를 엽니다(설정 "새 버전 알림"으로 끌 수 있음).
  **두 판은 서명이 달라 서로 덮어 설치할 수 없습니다** — 바꾸려면 앱을 지우고 다른 판을 설치한 뒤 PC를 다시 연결하세요([채널별 빌드](docs/PLAY_RELEASE.md)).
- **연결하기**: PC 트레이 아이콘 우클릭 → **설정…**(또는 트레이 아이콘을 눌러 Homebase 창의 **설정** 탭) → **휴대폰**(영어 Windows: Settings → Phone) → 쓸 경로를 고르고(기본: 전부) ENABLE과 관리자 승인 → 표시된 QR을 앱의 **기기 추가**로 스캔합니다.
  앱이 아직 없다면 휴대폰 **기본 카메라**로 QR을 찍으세요. 설치 안내 페이지가 열리고, 설치 후 그 페이지의 **앱에서 열기**로 바로 연결이 이어집니다.
  같은 화면의 CONNECTION PATHS에서 경로별 상태를 보고, Tailscale이 없으면 INSTALL(winget)로 설치합니다.
  QR은 5분 동안 한 번만 쓸 수 있고, 같은 화면에서 연결된 휴대폰을 해제할 수 있습니다.
- **푸시 알림 (UnifiedPush)**: PC 경보(프로세스·서비스·HTTP·포트 다운, 이벤트 로그, AI 조언), 부팅 알림, Windows 알림이 앱 알림으로 옵니다.
  휴대폰에 UnifiedPush 배포자 앱 하나가 필요합니다. [ntfy](https://ntfy.sh/)(무료, 계정 없음)를 Play 스토어나 F-Droid에서 설치하면
  Homebase 앱이 처음 PC를 연결할 때 알아서 켭니다(앱 **설정**의 **푸시 알림** 스위치).
  - **Google Play 서비스가 없는 휴대폰은 F-Droid판 ntfy**를 씁니다. F-Droid판은 ntfy 서버와 상시 연결을 하나 유지하고, 상시 알림을 하나 띄웁니다.
    휴대폰이 절전(Doze) 중일 때도 이 연결을 유지하려면 **ntfy의 배터리 최적화 예외**를 켜야 합니다(설정 → 앱 → ntfy → 배터리 → 제한 없음).
    켜지 않으면 절전 중 알림이 유지보수 창까지 늦어집니다. Homebase 앱이 이 상태를 감지해 푸시 알림 행에 안내합니다.
    Play판 ntfy는 ntfy.sh 메시지를 FCM으로 깨워 받으므로 이 설정이 필요 없습니다. 내용은 PC에서 휴대폰 키로 암호화(RFC 8291)되어
  ntfy 서버는 암호문만 봅니다. 알림 채널이 PC·앱별로 나뉘므로 Android 알림 설정에서 원하는 것만 끌 수 있습니다.
  - 전환 기간에는 Telegram이 대체 채널입니다. 푸시를 등록한 휴대폰이 없거나 전송이 실패한 경보만 Telegram으로 갑니다.
    **Windows 알림은 Telegram으로 보내지 않습니다**(평문 클라우드). 예전처럼 받으려면 `notificationForwarding.telegramFallback: true`.
  - Windows 알림 포워딩은 이제 기본 켜짐이며 1Password·Bitwarden·Authy 등은 항상 차단, 6자리 코드·비밀번호·토큰은 마스킹합니다.
    같은 앱의 알림은 `bundleSeconds`(기본 60초) 동안 한 건으로 묶고, 하루 `maxPushesPerDay`(기본 150건)를 넘으면 버립니다.
    ntfy.sh 익명 한도가 휴대폰(구독자) IP당 하루 250건이고 모든 PC가 이를 나눠 쓰기 때문입니다(2026-11-13 확인). PC가 여러 대면 이 값을 줄이세요. 설정 파일에 `"enabled": false`가 이미 적혀 있으면 그대로 꺼져 있습니다.
- **알림 센터**: 앱 첫 화면 위쪽 종 아이콘(안 읽은 개수 표시)에서 받은 푸시 알림 이력을 날짜별로 봅니다. 종류·PC로 거르고,
  눌러서 전문·PC 발송 시각을 보거나 그 PC를 엽니다. Android 알림 창에서 지웠거나 알림 권한이 꺼져 있던 알림도 남습니다.
  Android 알림을 누르면 그 PC 화면이 아니라 알림 센터의 그 알림이 펼쳐진 채로 열립니다(v0.63.0, 펼친 카드의 **PC 열기**로 PC 화면).
  이력은 최근 30일·최대 500건을 그 휴대폰에만 암호화해 보관하며(PC로 보내지 않음), 카드를 옆으로 밀면 하나씩(묶음은 통째로) 지우고
  잠깐 뜨는 **되돌리기**로 살릴 수 있습니다. 휴지통 아이콘은 종류·PC를 고른 상태면 그 목록만, 아니면 전부 지웁니다.
  같은 출처(앱·감시 종류)의 알림은 하루 단위로 한 묶음 카드로 접히고, 누르면 펼쳐집니다.
- **배터리 충전 완료 알림**은 설정 → 알림 → 받을 알림 → **다른 기기 알림**을 켜면 그 아래에 표시됩니다. 기본값은 꺼짐입니다.
  이 휴대폰에서 다른 기기의 ‘배터리 모아’가 보낸 충전 완료 알림만 거릅니다. 배터리 부족 경고와 연결된 기기의 배터리 잔량 표시는 그대로 유지됩니다.
- **알림 우선순위**: 앱 설정 → 알림 → "알림 우선순위"에서 종류별(Windows 앱 알림·감시 경보·다른 기기 알림…)·앱별로
  긴급(팝업+소리+진동) / 보통(소리+진동) / 조용히(무음) / 센터에만(알림 창에 안 띄움) 중에 고르거나 팝업·소리·진동을 따로 켜고 끕니다.
  "같은 출처끼리 묶기"를 켜 두면(기본) 같은 앱의 알림이 Android 알림 창에서 한 묶음으로 접혀(출처별 최근 8건) 목록이 길어지지 않습니다.
  기본값은 감시 경보(프로세스·서비스·웹사이트·포트)와 AI 세션 권한 요청·입력 대기만 긴급이고, 나머지(Windows 앱 알림·다른 기기 알림·AI 작업 끝·이벤트 로그·상태 조언·부팅)는
  조용히(소리·진동 없이 알림 창에만)입니다. 울려야 하는 앱은 앱별로 보통·긴급으로 올립니다.
- **PC 배지**: PC마다 색과 이름 첫 글자로 된 둥근 배지가 정해져, 그 PC의 알림 오른쪽·PC 목록 카드·알림 센터에 같은 모양으로 붙습니다.
  알림 머리줄은 "작업실 · 카카오톡"처럼 보낸 PC(다른 기기 알림은 그 기기)부터, 굵은 제목은 알림 내용만 보여 줍니다.
- **Homebase 창 (트레이 대시보드)**: 트레이 아이콘을 누르면 열리는 창 하나에서 위쪽 탭으로 **기기 · 알림 센터 · 설정**을 오갑니다(따로 뜨는 창 없음).
- **PC에서 기기 보기 (기기 탭)**: 왼쪽에 이 PC·연결한 PC·휴대폰 목록이, 오른쪽에 고른 기기의 상세가 나옵니다.
  PC는 휴대폰 앱의 PC 화면과 같은 수준(CPU·메모리·GPU 게이지와 60초 추이, 디스크 I/O·네트워크·핑·온도, 드라이브, 앱·프로세스·작업 목록)을
  실시간으로 보여 줍니다. 어느 쪽에서 연결했든 두 PC 모두 서로를 볼 수 있고(상대 PC도 v0.34.0 이상), 창을 숨기면 10초 안에 수집이 멈춥니다.
  휴대폰은 마지막 보고(배터리·온도·충전 방식, 메모리·저장공간·SD 카드, 네트워크·신호, Android 버전, 절전·발열·방해 금지, 알림 전달, 이 PC 푸시 등록 여부)를 보여 줍니다.
  휴대폰은 앱이 열려 있으면 약 1분마다, 닫혀 있으면 약 30분마다보고합니다. 아래 고정 알림을 켜 두면 배터리나 충전 상태가 바뀔 때마다 바로 보고합니다.
- **휴대폰에서 그룹 기기 보기**: 앱 첫 화면 **내 기기**에는 연결한 PC 아래에 그룹에 있지만 이 휴대폰이 직접 연결하지 않은 기기(다른 휴대폰, 아직 연결 전인 PC)가
  함께 보이고, 맨 아래에 지금 보는 기기가 "이 기기"로 나옵니다(v0.76.0부터 모두 같은 모양의 카드). 휴대폰은 "17분 전 보고"처럼 마지막 보고 시각을 보이고,
  위쪽 온라인 수는 PC만 셉니다. 카드를 누르면 상세가 열립니다(v0.69.0). 휴대폰은 PC 기기 탭과 같은 마지막 보고(배터리·온도·충전 방식, 메모리·저장공간·SD 카드,
  네트워크·신호, Android 버전, 절전·발열·방해 금지, 알림 전달)를, PC는 CPU·메모리·가동 시간·버전을 보여 줍니다. 휴대폰끼리는 직접 연결할 수 없어
  실시간이 아니고, PC는 그룹이 곧 직접 연결하면 실시간 상태와 원격 기능을 쓸 수 있습니다(목록을 당겨서 새로고침하면 바로 다시 시도).
- **내 기기를 알림창에 고정** (v0.77.0, 지금 모양과 실시간 보고는 v0.78.2): 휴대폰 앱 **설정 › 다른 기기**에서 켜면 "내 기기 3대" 아래에
  "태블릿 18% · S24 95% ⚡"처럼 이 기기를 포함한 내 기기의 배터리를 적은 순서로 계속 봅니다. 배터리가 없는 PC는 이름만 나오고, 응답 없는 PC는 나오지 않습니다.
  켜 둔 기기는 배터리나 충전 상태가 바뀔 때마다 바로 보고하고, 화면이 켜져 있는 동안 약 1분마다 다른 기기의 값을 받습니다. 그래서 서로 바로 보려면 기기마다 켜야 합니다.
- **기기 별칭 (그룹 공유)**: 휴대폰 앱의 PC 카드 메뉴 "별칭 지정", 또는 트레이 대시보드의 기기 이름 옆 연필 버튼(F2, 목록에서 오른쪽 클릭)으로
  별칭을 정하면 그룹의 모든 휴대폰·PC에 그 이름으로 보입니다(대시보드·알림 센터·알림 풍선·설정의 기기 목록, 휴대폰의 PC 목록·알림).
  원래 이름은 작은 글씨로 함께 보이고, 마지막에 정한 이름이 이깁니다. 다른 PC에는 바로, 휴대폰에는 PC 목록을 새로고침할 때(앱이 열려 있으면 10분 안에) 반영됩니다.
- **기기 그룹**: 연결은 그룹 가입입니다. 휴대폰을 한 PC에 연결하든 PC끼리 연결하든, 몇 분 안에 그룹의 모든 PC·휴대폰이 서로 연결됩니다
  (예: 휴대폰에 PC1·PC2를 연결해 두면 PC1과 PC2도 서로 연결되어 대시보드에서 서로를 봅니다). 트레이에서 휴대폰 '연결 해제'나 PC '연결 끊기'를 하면
  그룹의 모든 PC에서 빠지고, 휴대폰 앱에서 PC를 삭제하면 그 휴대폰만 그 PC에 다시 붙지 않습니다. 그룹의 PC는 v0.35.0 이상이어야 합니다.
  앱을 다시 설치하거나 GitHub판·Play판을 바꿔 다시 연결하면 휴대폰이 새로 추가되고 예전 연결이 남습니다. 설정 › 휴대폰의 연결된 휴대폰 목록이
  그 항목에 "예전 연결로 보입니다"를 붙이고, 위의 **예전 연결 정리**로 확인한 뒤 그룹 전체에서 뺍니다(v0.58.0).
  정리하기 전에도 그 항목은 휴대폰의 기기 목록·보낼 곳과 Homebase 창 기기 탭에서 숨겨지고, 기기 탭 아래 **정리…**가 이 화면으로 데려옵니다(v0.59.0).
- **클립보드 보내기**: PC 트레이 아이콘 우클릭 → **클립보드 보내기 ▸** 에서 휴대폰이나 다른 PC를 고르면 지금 클립보드의 텍스트가 그 기기의 클립보드에 들어갑니다.
  휴대폰에서는 아무 앱의 공유 메뉴에서 **Homebase**, 빠른 설정 타일 **클립보드 → PC**, PC 카드 메뉴의 **클립보드 보내기**로 보냅니다(마지막으로 보낸 PC를 기억).
  Homebase 창 기기 목록에서는 휴대폰·PC를 고르고 **Ctrl+V**를 누르거나, 기기를 오른쪽 클릭 → **클립보드 보내기**로 지금 복사해 둔 것(텍스트·그림·탐색기에서 복사한 파일)을 그 기기로 바로 보냅니다. "이 PC"를 고른 채 Ctrl+V를 누르면 받을 기기를 고르는 창이 뜹니다.
  감시하는 것이 아니라 누를 때 한 번 보내는 기능입니다(Android는 백그라운드에서 클립보드를 읽지 못하게 함). 휴대폰으로 가는 긴 텍스트(한글 약 1천 자 넘게)는 알림을 눌러 받고, PC가 10분 동안 보관합니다.
  내용은 기기·PC 쌍마다 다른 키로 한 번 더 암호화되어 토큰을 본 쪽도 읽지 못하고, 로그에는 남지 않습니다. 양쪽 모두 v0.49.0 이상이어야 합니다.
  주고받은 텍스트는 양쪽 알림 센터의 **받은 클립보드**·**보낸 클립보드**에 30일 동안 남습니다(앞 2,000자, v0.57.0). 휴대폰은 "복사했습니다" 알림을 누르면
  그 항목이 펼쳐진 채로 열리고, 거기서 다시 **복사**하거나 **삭제**합니다. PC는 항목의 **클립보드에 복사**로 다시 넣습니다. 비밀번호 관리자가 복사한 민감한 내용은 길이만 남기고 텍스트는 남기지 않습니다.
  **바로 보내기**(v0.61.0): 휴대폰 설정 › 공유의 **PC 바로가기로 공유하면 바로 보내기**를 `링크만`이나 `링크와 텍스트`로 켜면, 공유 메뉴 위쪽의 PC 바로가기를 누를 때 확인 화면 없이 바로 보냅니다.
  PC는 Homebase 설정의 **휴대폰에서 바로 보낸 것**에서 바로 클립보드에 넣을 범위(모든 텍스트 / 링크가 있는 것만 / 지정한 사이트의 링크만 — 기본 `threads.com`, `threads.net`)를 고릅니다.
  범위 밖은 클립보드를 건드리지 않고 알림의 **클립보드에 복사**로 넣습니다. 그래서 Threads 링크를 공유하면 PC의 클립보드 감시 다운로더(예: Threads Archiver)가 바로 받습니다([설계](docs/QUICK_SEND.md)).
  다른 앱도 PC 바로가기를 열 수 있으므로 휴대폰 쪽은 기본 꺼짐이고, 1분에 10번까지만 바로 보냅니다.
- **휴대폰 → PC 파일 보내기**: 아무 앱의 공유 메뉴에서 **Homebase**를 고르거나(여러 개·모든 형식), PC 카드 메뉴의 **파일 보내기**, 빠른 설정 타일(클립보드의 사진)로 보냅니다.
  공유 메뉴의 Homebase는 **공유 센터**를 엽니다: 고른 사진·파일 미리보기(**+ 더 고르기**), 연결된 PC와 같은 PC에 연결된 다른 휴대폰을 체크로 여러 대 고르고 **공유 시작**. 다른 휴대폰에는 PC를 거쳐 전해집니다. Android 10 이상은 공유 시트 맨 위 줄에 PC가 바로 보입니다.
- **원격 명령**: 앱의 PC 화면 "원격 명령"에서 잠그기·화면 끄기·미디어(재생/일시정지·다음·이전)·볼륨·다시 시작·절전과 PC에서 등록한 사용자 정의 명령을 실행합니다. PC 설정 › 휴대폰 › 원격 명령에서 무엇을 허용할지 고릅니다(잠그기·미디어는 기본 켬, 다시 시작·절전은 꺼짐). 다시 시작은 PC에 60초 카운트다운과 취소가 뜨고, 다시 켜지면 휴대폰에 알립니다. 시스템 명령과 사용자 정의 명령은 휴대폰 잠금 해제를 한 번 더 요구합니다. 절전·꺼진 PC는 같은 Wi-Fi에서 **깨우기**(Wake-on-LAN, BIOS에서 켜야 함)로 켭니다.
  PC가 파일을 받으면 시계 위에 Windows 알림이 뜹니다(사진 한 장이면 미리보기, **열기**·**폴더 열기**). 방해 금지 중에는 알림 센터에만 들어갑니다.
  PC나 다른 휴대폰이 보낸 파일은 알림이 오면 휴대폰이 바로 받기 시작합니다(모바일 데이터에서 25MB가 넘으면 묻고, 앱 설정 "모바일 데이터에서도 자동으로 받기"로 허용). 주고받은 파일은 앱 알림 센터의 받은 파일·보낸 파일에 남습니다(휴대폰의 보내기 알림을 누르면 보낸 파일이 열립니다).
  PC의 `다운로드\Homebase`에 저장되고, 사진 한 장이면 PC 클립보드에도 들어갑니다. 풍선을 누르면 탐색기에서 보이고, PC 알림 센터에 이름·크기가 남습니다.
  큰 파일은 4MB 조각으로 백그라운드에서 보내고(Android 14+는 사용자 시작 전송), 네트워크가 끊겨도 이어 갑니다. 한 번에 20개·파일 2GB·합계 4GB까지.
  PC에 로그인한 사용자가 없으면 하루 동안 보관했다가 다음 로그인 때 저장합니다. 서비스(SYSTEM)는 사용자 폴더에 쓰지 않고 트레이가 사용자 권한으로 저장하며, 받은 파일에는 인터넷 표시(MOTW)가 붙습니다.
  양쪽 모두 v0.50.0 이상이어야 합니다.
- **Android 화면 제어**(v0.70.0): PC 앞에서 내 Android 기기(태블릿 등) 화면을 창으로 띄우고 마우스·키보드로 조작합니다.
  Homebase 창 설정 › **화면 제어**에서 켜고, scrcpy가 없으면 **scrcpy 설치**(winget, 관리자 불필요)를 누릅니다. 기기에서
  개발자 옵션 › 무선 디버깅(또는 USB 디버깅)을 켜고 처음 한 번 그 탭에서 페어링 코드로 이 PC를 페어링하면, 기기 화면의
  **[화면 제어]**가 같은 Wi-Fi·USB로 연결해 scrcpy를 엽니다. 기기가 허용한 PC에서만 되고, 다른 기기나 원격 요청으로는
  시작되지 않습니다. 디버깅을 켜 두면 일부 금융 앱이 실행을 거부하므로 보조 기기에 권합니다(`docs/ANDROID_SCREEN_CONTROL.md`).
- **PC → 휴대폰·다른 PC 파일 보내기**: 트레이 아이콘 우클릭 → **파일 보내기 ▸** 에서 기기(또는 모든 기기)를 고르고 파일을 고릅니다. **클립보드 보내기**도 탐색기에서 복사한 파일·캡처한 그림을 파일로 보냅니다.
  탐색기에서 파일·폴더를 오른쪽 클릭 → **보내기 › Homebase**(Windows 11은 "추가 옵션 표시" 안)로 보내거나, Homebase 창 기기 목록의 휴대폰·PC에 끌어다 놓아도 됩니다. 폴더와 20개가 넘는 파일은 물어본 뒤 zip 하나로 묶어 보냅니다.
  주고받은 파일은 Homebase 창 알림 센터의 **받은 파일**·**보낸 파일** 칸에 이름·크기·기기만 남습니다. 한 방향마다 PC가 한꺼번에 보관하는 양은 설정 파일의 `mobile.filesStoreGiB`(기본 10)입니다.
  휴대폰은 알림을 받고, 와이파이에서 25MB 이하는 바로, 그보다 크면 **받기**를 눌러 받습니다. 사진·동영상은 갤러리(Pictures/Homebase), 그 밖은 Download/Homebase에 저장됩니다.
  다른 PC는 휴대폰에서 받을 때처럼 다운로드\Homebase에 저장합니다. 기기마다 결과가 풍선으로 오고, 꺼진 휴대폰을 위해 PC가 하루 동안 파일을 보관합니다. 휴대폰 앱은 v0.51.0 이상이어야 합니다([설계안](docs/FILE_SHARE.md)).
- **PC 알림 센터 (알림 센터 탭)**: Homebase 창의 **알림 센터** 탭입니다(탭과 트레이 메뉴에 안 읽은 개수 표시). 트레이 메뉴 "알림 센터"나 다른 기기 알림 풍선을 눌러도 이 탭으로 열립니다.
  휴대폰이나 연결한 PC가 이 PC로 보낸 알림과 이 PC의 경보(이벤트 로그·감시 대상·개발 서버)를 날짜별로 보여 주고, 왼쪽 목록에서 출처별로 거를 수 있습니다.
  Agent가 30일(중계 알림은 최대 500건) 보관하며, 이 PC 자신의 Windows 알림은 Windows 알림 센터에 있으므로 넣지 않습니다.
  다른 기기에서 온 알림은 줄 오른쪽 **×**로 하나씩 지우고, 왼쪽 아래 버튼은 고른 출처만(예: "보낸 클립보드 비우기") 또는 **전체**에서 모두 지웁니다(v0.63.0).
  이 PC의 경보는 진단과 같은 경보 반복 방지에도 쓰여 지우지 않고 30일 뒤 정리됩니다.
- 프로세스별 네트워크는 Agent가 관리자 권한(서비스)으로 돌 때만 집계되고, Claude 세션은 제목·폴더·시간만 읽습니다(대화 내용은 읽지 않음).
  설정의 `mobile.claudeSessions: false`로 끌 수 있습니다. 프로토콜은 [`docs/MOBILE_PROTOCOL.md`](docs/MOBILE_PROTOCOL.md)를 참고하세요.

## 🌡️ 온도 모니터링

휴대폰 앱과 트레이 기기 허브의 PC 화면, Telegram `/status`·조언(`/advise`)에 CPU·보드 온도가 함께 표시됩니다. 센서 백엔드는 두 가지입니다.

- **기본값 — WMI/ACPI 센서:** 커널 드라이버를 로드하지 않아 백신에 탐지되지 않습니다. 다만 메인보드 ACPI 존 온도만 제공하며, **많은 데스크톱은 이 값을 노출하지 않아** 온도가 표시되지 않을 수 있습니다.
- **정밀 센서(opt-in) — LibreHardwareMonitor:** CPU 코어별·GPU·보드 온도까지 읽지만, 이를 위해 **WinRing0 커널 드라이버**를 로드합니다. Windows Defender는 이 드라이버를 취약 드라이버(`VulnerableDriver:WinNT/Winring0`)로 분류합니다.

정밀 센서를 켜려면 **관리자 PowerShell**에서:

```powershell
& "C:\Program Files\Homebase\enable-temperature.ps1"
```

이 스크립트는 설정을 `LibreHardware`로 바꾸고, 드라이버에 대한 **Defender 예외를 자동 등록**한 뒤 서비스를 재시작합니다. 되돌리려면 `-Disable`을 붙여 실행하세요.

> **보안 주의:** Defender 예외는 백신 *탐지*만 숨깁니다. 이 PC가 취약 드라이버 차단목록(메모리 무결성/HVCI/Smart App Control — 최신 Windows 11에서 기본 켜짐)을 적용 중이면, 예외와 무관하게 드라이버 로드가 커널 수준에서 차단되어 온도가 여전히 비어 있을 수 있습니다. 그 경우 기본 WMI 센서를 유지하세요.

## 🏗️ 아키텍처

```
┌─ Homebase 앱 (Android)
├─ 다른 PC (Homebase)
│     LAN(TLS) · Tailscale — 인터넷에는 포트를 열지 않음
▼
로컬 Windows PC
├─ LocalOpsBot.Agent (Windows 서비스)
│     • 상태 수집 · 프로세스/서비스/이벤트 감시
│     • 모바일 API · 페어링 · 기기 허브(M-27)
│     • 알림 중계 · 암호화 푸시 전송
│     • Telegram 폴링(대체 채널)
│        ▲
│        │ Named Pipe IPC
│        ▼
├─ LocalOpsBot.Tray (사용자 세션 앱)
│     • Windows 알림 수집 · 필터/마스킹
│     • Homebase 창 (기기 · 알림 센터 · 설정 탭)
├─ LocalOpsBot.Data (SQLite)
│
└─ outbound HTTPS만
      → UnifiedPush(ntfy) → 휴대폰 알림
      → Telegram Bot API (대체 채널)
```

## 🛠️ 기술 스택

<p>
  <img src="https://img.shields.io/badge/.NET_10-512BD4?logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/C%23-239120?logo=csharp&logoColor=white" alt="C#">
  <img src="https://img.shields.io/badge/SQLite-003B57?logo=sqlite&logoColor=white" alt="SQLite">
  <img src="https://img.shields.io/badge/WPF-0C54C2?logo=windows&logoColor=white" alt="WPF">
  <img src="https://img.shields.io/badge/Kotlin-7F52FF?logo=kotlin&logoColor=white" alt="Kotlin">
  <img src="https://img.shields.io/badge/Jetpack_Compose-4285F4?logo=jetpackcompose&logoColor=white" alt="Jetpack Compose">
  <img src="https://img.shields.io/badge/UnifiedPush-1E88E5" alt="UnifiedPush">
  <img src="https://img.shields.io/badge/Telegram_Bot_API-26A5E4?logo=telegram&logoColor=white" alt="Telegram Bot API">
  <img src="https://img.shields.io/badge/xUnit-5E5E5E?logo=xunit&logoColor=white" alt="xUnit">
  <img src="https://img.shields.io/badge/Serilog-2C3E50?logo=serilog&logoColor=white" alt="Serilog">
</p>

| 구성요소 | 기술 |
|---|---|
| 런타임 | .NET 10 |
| 언어 | C# 12 |
| IPC | Named Pipes (length-prefixed JSON) |
| 데이터베이스 | SQLite via Microsoft.Data.Sqlite |
| UI (트레이) | WPF |
| 휴대폰 앱 | Kotlin · Jetpack Compose (Android 8.0+, target API 36) |
| 푸시 | UnifiedPush + RFC 8291 메시지 암호화 (의존성 없이 플랫폼 암호) |
| 봇 프로토콜 | Telegram Bot API (long polling, 대체 채널) |
| DI/호스팅 | Microsoft.Extensions.Hosting |
| 로깅 | Serilog |
| 테스팅 | xUnit |

## 📁 프로젝트 구조

```
homebase/
├─ src/
│  ├─ LocalOpsBot.Core/           # 도메인 모델, 인터페이스
│  ├─ LocalOpsBot.Protocol/       # 기기 간 메시지 형식(Device Hub)
│  ├─ LocalOpsBot.Infrastructure/ # Telegram, 푸시, Windows 수집기
│  ├─ LocalOpsBot.Data/           # SQLite 영속성
│  ├─ LocalOpsBot.Agent/          # Windows 서비스 진입점, 모바일 API
│  └─ LocalOpsBot.Tray/           # WPF 트레이 앱
├─ mobile/                        # Android 앱 (Kotlin/Compose, github·play 채널)
├─ tests/
│  └─ LocalOpsBot.Tests/          # 단위 및 통합 테스트
├─ installer/                     # PowerShell 스크립트
├─ config/                        # 설정 예시
├─ docs/                          # GitHub Pages 랜딩·페어링 안내 페이지, 설계 문서
├─ guide/                         # 디자인 규칙 (불 켜진 집)
└─ tools/                         # 그림 만들기 등 개발용 스크립트
```

## 📄 라이선스

MIT &mdash; 자세한 내용은 [LICENSE](LICENSE) 파일을 참고하세요. 앱·PC 프로그램의 정보 처리는 [개인정보처리방침](https://jeiel85.github.io/homebase/privacy/)에 있습니다.

---

<p align="center">
  <sub>.NET과 ❤️로 만들었습니다</sub>
</p>
