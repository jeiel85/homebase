# 승격 단계 수동 점검표

업데이트 설치와 설정 저장은 관리자 권한(UAC)이 필요한 단계를 거칩니다. 자동 테스트는 이 단계의 판단과 파일 처리까지만
확인하고, CI 러너에서는 UAC를 띄울 수 없습니다. 그래서 **이 단계를 바꾼 릴리스**는 머지 전이나
배포 직후에 관리자 PC에서 아래를 직접 확인합니다. 바꾸지 않은 릴리스는 건너뜁니다.

해당 코드: `LocalOpsBot.Updater`(`Homebase.Updater.exe`: 업데이트·설정·토큰), `ElevatedConfig`·`SecretPipe`(Tray),
`TelegramTokenStore`(Core), `ProgramDataAcl`(Agent), `installer/`. 로그: `%ProgramData%\Homebase\logs\`의 `update.log`, `agent-YYYYMMDD.log`, `tray.log`.

## 업데이트 설치

1. 트레이 › 설정 › 업데이트에서 새 버전을 설치합니다(사람이 누르는 경로). UAC 창이 한 번 뜹니다.
   - [ ] 승인하면 서비스가 멈췄다가 다시 시작되고, 트레이가 새 버전으로 다시 뜹니다.
   - [ ] UAC 창의 프로그램 이름이 `Homebase Updater`입니다(v0.75.0 이상에서 시작한 업데이트).
   - [ ] `update.log`에 `Installing into <설치 폴더>`가 실제 설치 폴더로, 이어서 `Signature verified`가 찍히고 오류 없이 끝납니다.
   - [ ] AhnLab V3가 켜진 PC에서도 끝까지 진행되고, 새 버전의 `Agent\Homebase.Updater.exe`가 남아 있습니다.
   - [ ] `%ProgramData%\Homebase_Update_*` 작업 폴더가 남지 않습니다.
2. 같은 경로에서 UAC를 **거부**합니다.
   - [ ] 아무것도 바뀌지 않고, 승인되지 않았다는 안내가 뜹니다. 서비스는 계속 돕니다.
3. 무인 설치(시작 카운트다운)를 자리를 비운 채 둡니다.
   - [ ] 승인되지 않으면 안내 모달 없이 끝나고, 다음 업데이트 창이 결과를 보여 줍니다(M-55).
4. 기본 폴더(`C:\Program Files\Homebase`)가 **아닌** 곳에 설치한 PC가 있으면 거기서 1번을 합니다.
   - [ ] 새 파일이 그 폴더에 들어가고, `C:\Program Files\Homebase`가 새로 생기지 않습니다.

## 설정 저장

트레이 설정 창에서 Agent 설정(예: 모니터 임계값, 알림 전달)을 바꾸고 저장합니다. UAC 창이 한 번 뜹니다.

- [ ] UAC 창의 프로그램 이름이 `Homebase Updater`입니다(v0.75.1 이상). PowerShell 창이 뜨지 않습니다.
- [ ] AhnLab V3가 켜진 PC에서도 저장됩니다.
- [ ] 승인하면 `%ProgramData%\Homebase\config\appsettings.json`이 바뀌고 Agent가 다시 시작됩니다. `update.log`에 `Configuration saved.`가 찍힙니다.
- [ ] 저장 중에도 `appsettings.json`이 사라지는 순간이 없습니다(한 번의 이름 바꾸기로 교체). 저장 직후
      `agent-*.log`에 설정을 빈 값으로 읽었다는 경고가 없습니다.
- [ ] 새 파일의 소유자가 Administrators이고, ACL은 폴더에서 상속한 것뿐입니다
      (`Get-Acl $env:ProgramData\Homebase\config\appsettings.json | Format-List Owner, Access`).
- [ ] `config\` 폴더에 `appsettings.*.new` 임시 파일이 남지 않습니다.
- [ ] UAC를 거부하면 설정 파일이 그대로이고, 저장하지 못했다는 안내가 뜹니다.

## 데이터 폴더 권한(ACL)

- [ ] 서비스를 다시 시작해도 데이터 폴더의 ACL이 그대로입니다(이미 맞으면 다시 쓰지 않음). 다시 시작 전후
      `Get-Acl $env:ProgramData\Homebase | Format-List Access` 결과가 같고, `agent-*.log`에 ACL 오류가 없습니다.
- [ ] 일반 사용자 계정으로 `%ProgramData%\Homebase\config`에 파일을 만들 수 없습니다.

## 텔레그램 토큰 (v0.74.8, M-108)

- [ ] 토큰이 환경변수에 있던 PC를 업데이트: `agent-*.log`에 옮겼다는 줄이 있고, `HOMEBASE_TELEGRAM_TOKEN` Machine 변수가 없어졌으며,
      봇이 `/ping`에 답합니다.
- [ ] 트레이에서 토큰을 저장: `%ProgramData%\Homebase\secrets\telegram-token`이 새 값으로 바뀌고 봇이 답합니다. 채팅 ID도 설정에 들어가고
      다른 설정은 그대로입니다.
- [ ] 그 UAC 창에서 '자세히 표시'로 본 명령줄에 토큰이 없습니다(v0.75.1, M-111).
- [ ] 다른 관리자 계정으로 승인해도 저장됩니다(일반 계정으로 쓰는 PC가 있으면).
- [ ] 관리자 권한 없는 창에서 그 파일을 열 수 없고, 상황판의 텔레그램 칩은 켜짐으로 보입니다.

## 설치·제거

- [ ] 새로 설치(`Homebase-Setup.exe`): 서비스 등록, 트레이 시작 앱 등록, 데이터 폴더 ACL.
- [ ] 이전 버전 위에 덮어 설치: 설정·기기 목록·알림 이력이 그대로입니다.
- [ ] 제거: 서비스와 시작 앱이 빠지고, 사용자 프로필의 `.claude\settings.json`에서 Homebase 훅만 빠집니다.

## 알려진 한계

- 손으로 돌리는 스크립트(`install-service.ps1`, `register-startup-tray.ps1`, `enable-temperature.ps1`)는 서비스가 도는
  폴더를 따라갑니다(v0.74.3부터). 서비스가 없는 PC에서는 `C:\Program Files\Homebase`가 기본이고 `-InstallDir`로 바꿉니다.
