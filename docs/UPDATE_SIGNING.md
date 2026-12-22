# 업데이트 서명

PC용 Homebase(v0.75.0부터)는 개발자의 서명이 있는 업데이트만 설치합니다(DECISIONS M-110). 비밀 키는 GitHub에 없으므로,
GitHub 계정이나 CI가 탈취돼도 설치된 PC에 업데이트로 코드를 넣을 수 없습니다.

| 무엇 | 어디 |
|---|---|
| 비밀 키 두 개(평소 키 `main`, 예비 키 `spare`) | 암호를 건 `.pem` 파일. 저장소와 GitHub 밖에, 서로 다른 곳에 보관 |
| 공개 키 | `src/LocalOpsBot.UpdateSigning/trusted-update-keys.txt` (앱에 들어감, 커밋함) |
| 서명 | 릴리스의 `Homebase-Setup.zip.sig` — 버전·크기·SHA-256을 함께 서명 |
| 확인하는 곳 | 내려받을 때 `UpdateService`, 관리자 권한에서 `Agent\Homebase.Updater.exe`가 다시 한 번 |

## 처음 한 번: 키 만들기

저장소 폴더에서 실행합니다. 암호는 12자 이상이고, 입력해도 화면에 나오지 않습니다. 경로는 USB 등 실제 보관할 곳으로 바꿉니다.

```powershell
dotnet run --project tools/UpdateSigner -- new-key main E:\homebase-update-main.pem
dotnet run --project tools/UpdateSigner -- new-key spare F:\homebase-update-spare.pem
```

명령이 공개 키를 `trusted-update-keys.txt`에 더하므로 그 파일만 커밋합니다. `.pem` 파일과 암호는 커밋하거나 메신저·메일로
보내지 않습니다. 키 파일마다 사본을 하나씩 더 두고, 암호는 키 파일과 다른 곳(암호 관리자 등)에 적어 둡니다.
공개 키가 두 개 미만이면 `release.yml`이 첫 단계에서 멈춥니다.

## 릴리스할 때마다

1. 평소처럼 태그 `vX.Y.Z`를 올립니다. `release.yml`이 끝나면 릴리스가 **초안**으로 생깁니다. 아직 아무에게도 보이지 않습니다.
2. 비밀 키가 있는 PC에서 태그와 같은 코드(보통 최신 main)로 실행합니다.

   ```powershell
   .\scripts\sign-release.ps1 -Tag vX.Y.Z -KeyFile E:\homebase-update-main.pem
   ```

   들어간 커밋을 보여 주고, 암호를 물어 서명하고, 서명 파일을 올린 뒤, 한 번 더 물어보고 공개합니다.
   **모르는 커밋이 보이면 멈춥니다.** 서명한 것은 모든 PC가 믿고 설치합니다.

휴대폰 GitHub판도 공개된 릴리스만 보므로 이때부터 업데이트됩니다. Play 업로드(`play-release.yml`)는 서명과 상관없이 태그를 올리면
곧바로 진행됩니다. `Homebase-Setup.zip.sha256`은 v0.75.0 전 버전이 올라오는 데 필요하므로 계속 올립니다.

## 키를 잃었거나 바꿀 때

새 키를 넣는 릴리스는 **직전 릴리스가 이미 아는 키**로 서명해야 합니다. 스크립트가 확인합니다.

- **평소 키를 잃음**: 새 키를 다른 이름(예: `main2`)으로 만들고, `trusted-update-keys.txt`에서 `main` 줄을 지운 릴리스를
  예비 키로 서명합니다.
- **평소 키나 암호가 샜을 수 있음**: 위와 같이 하되 바로 합니다. 이 릴리스를 받기 전의 PC는 샌 키도 계속 믿습니다.
- **예비 키를 잃음**: 새 예비 키를 만들고 옛 줄을 지운 릴리스를 평소 키로 서명합니다.
- **둘 다 잃음**: 설치된 PC는 더 업데이트할 수 없습니다. 새 키 두 개로 릴리스하고, PC마다 `Homebase-Setup.exe`로 한 번 덮어
  설치합니다. 설정과 기기 연결은 그대로 남습니다.

한참 꺼져 있던 PC는 그 PC에 설치된 버전이 아는 키로 서명된 릴리스만 받습니다. 키를 두 번 바꾸는 동안 꺼져 있었다면 `Setup.exe`로
설치해야 할 수 있습니다.

## 막지 못하는 것

- **첫 설치**: `Homebase-Setup.exe`와 `bootstrap.ps1`은 GitHub에서 받은 그대로 실행됩니다.
- **서명 전에 이미 변조된 빌드**: CI가 만든 파일에 서명하므로, CI가 탈취된 줄 모르고 서명하면 막지 못합니다.
- **휴대폰 GitHub판**: APK 서명 키는 GitHub 비밀 값에 있습니다(M-12).
