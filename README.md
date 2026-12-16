# 코어닷 관리센터 (coredot-setup)

키오스크 PC 에 필요한 **프린터 드라이버 · 프로그램 · 코어닷프린터를 한 번에 설치하고, 이후 업데이트와 새 프로그램까지 알아서 챙기는** 설치기 겸 관리 프로그램입니다.

## 새로 설치 (새 PC · 예전 설치를 걷어 내고)

예전 코어닷프린트 · 중앙제어 · 관리센터(옛 번호 1.0.0~1.0.7)가 깔린 PC 는 먼저 1번으로 정리합니다. 처음 쓰는 PC 는 2번부터.

1. **예전 설치 정리** — [CoreDotCleanup.ps1 받기](https://github.com/CoreDotToday/coredot-setup/releases/latest/download/CoreDotCleanup.ps1) (저장소의 [`tools/정리.ps1`](tools/정리.ps1) 과 같은 파일)
   - 받은 **CoreDotCleanup.ps1 을 오른쪽 클릭 → 'PowerShell 에서 실행'** → 관리자 확인 창에서 [예] (관리자가 아니면 스스로 관리자 창으로 다시 뜹니다.
     다른 관리자 계정으로 확인해도 처음 실행한 사용자(키오스크 계정)의 자동 실행 · 풀린 폴더 · 보낼 줄 · 바로 가기를 봅니다)
   - 메뉴에 그것이 없거나 막히면: PowerShell 에서 `powershell -ExecutionPolicy Bypass -File "$env:USERPROFILE\Downloads\CoreDotCleanup.ps1"`
   - 지울 것 · 남길 것을 다 보여 주고 **[Y/N]** 을 한 번 묻습니다. 먼저 보기만: 끝에 `-WhatIf`. 끝나면 엔터를 누를 때까지 창이 열려 있습니다.
     지울 것이 없으면 '지울 것이 없습니다' (두 번 실행해도 됨). 관리센터 제거 창에서 [아니요] 거나 하나라도 실패하면 그렇다고 알리고 끝 코드 1
   - 지움: 관리센터 제거(그 제거 창에서 [예] — 맨 먼저, 취소 · 실패면 다른 것은 안 지움), 코어닷프린트 · 중앙(central.exe) 끄기(exe 자리가 맞는 것만),
     예약 작업 `\CoreDot\`, `C:\CoreDotPrinter\CoreDotPrinter.exe` (+ .bak · .prev.exe · .download · version.txt), `중앙제어\central.exe` · `central.exe.json`,
     CoreDotPrinter.exe 자동 실행(그 사용자의 `HKU\<SID>` · HKLM), 바탕 화면 · 시작 메뉴 바로 가기, `%LOCALAPPDATA%\CoreDotPrinter\<판 번호>` 옛 풀린 폴더
   - 남김: `%LOCALAPPDATA%\CoreDotPrinter` (설정 · 보낼 줄 · 날짜별 매수 · 로그), `%LOCALAPPDATA%\CoreDotKiosk` · `%LOCALAPPDATA%\CoreDot`,
     `C:\CoreDotPrinter\중앙제어\데이터` (중앙 데이터 폴더 전부), `C:\CoreDotPrinter\config.json`, 프린터 드라이버 전부,
     `C:\ProgramData\CoreDot\kiosk-backup.json` (키오스크 설정 되돌리기 값 — 관리센터 제거가 그 폴더를 지우므로 제거 전에 챙겼다가 제자리에,
     폴더는 SYSTEM · 관리자만 쓰기. 사본은 임시 폴더 `CoreDot-정리-백업-<때>`)
   - 코어닷프린트에 아직 중앙에 못 보낸 장이 있으면 먼저 알려 줍니다 (보낼 줄은 남으므로 새로 깐 코어닷프린트가 이어서 보냄)
2. **[CoreDotSetup.exe 받기](https://github.com/CoreDotToday/coredot-setup/releases/latest/download/CoreDotSetup.exe)** (로그인 필요 없음)
3. 실행 → 관리자 확인 [예] → 설치할 것 고르기 → **[설치]**
   - 코드서명이 없어 처음엔 파란 경고가 뜰 수 있습니다: [추가 정보] → [실행]
4. 끝나면 바탕 화면에 **코어닷 관리센터** · **코어닷프린터** 가 생깁니다. 프린터 USB 는 설치 후에 꽂아도 됩니다.
   관리센터 창 위 제목 옆에 판과 빌드 시각이 보입니다 (예: `v1.0.0 · 12-17 21:30`)

설치할 수 있는 것 — [`catalog.json`](catalog.json) 에 적힌 것 중 고른 것 (처음엔 전부 체크):

| 항목 | 종류 |
|---|---|
| Epson L8050 · L18050 | 프린터 드라이버 |
| Epson CW-C6540A | 라벨 프린터 드라이버 |
| Evolis 카드 프린터 (Agilia 등) | 프린터 드라이버 |
| IDP SMART-32 | 프린터 드라이버 (상태 감시 Watchman 자동 실행) |
| .NET 9 데스크톱 런타임 | SMART Agent 실행에 필요 (SMART Utility 를 고르면 저절로 먼저 설치) |
| IDP SMART Utility | IDP 카드 프린터 관리 프로그램 + SMART Agent (자동 실행) |
| Logi Tune | 로지텍 카메라 · 헤드셋 프로그램 |
| 코어닷프린터 | [coredot-printer-v2](https://github.com/CoreDotToday/coredot-printer-v2) 최신 릴리스 |

Windows 10 / 11 64비트, 인터넷 필요. 창 없이 설치: `CoreDotSetup.exe --setup /silent` (전부) · `--setup /silent /items:idp-smart32,coredotprinter` (적은 것만 — id 는 catalog.json, 코어닷프린터는 `coredotprinter`)

## 판 번호 1.0.0 새 출발 (2026-12-17)

관리센터 · 코어닷프린트 · 중앙을 모두 **1.0.0** 부터 다시 셉니다. 관리센터의 옛 릴리스 · 태그 v1.0.0~v1.0.7 은 지우고 새 v1.0.0 을 냅니다 (태그 v1.0.0 을 다시 씀).

- 옛 번호와 새 번호를 숫자로 견주지 않습니다: catalog.json `manager.series` = **2** (새 번호). 새 관리센터(`Program.Series = 2`)는
  `series` 가 없거나 1 인 목록(옛 1.0.7 이 적힌 것)을 '새 판' 으로 보지 않아 옛 판으로 내려 깔지 않습니다. 판이 더 낮은 목록도 절대 내리지 않습니다
- 옛 번호 관리센터(1.0.7 등)는 새 1.0.0 을 '더 낮은 판' 으로 보아 스스로 바뀌지 않습니다 — 그런 PC 는 위 **새로 설치** 대로 정리 → 새로 설치
- 작은 고침은 같은 판 번호로 다시 냅니다 (**수정판**, `publish-manager.ps1 -Patch`) — 깔린 관리센터는 파일(SHA-256)이 다르면 스스로 바꿉니다.
  어느 빌드인지는 창 위 · 시작 화면 · 설치 창의 `v1.0.0 · 12-17 21:30` 과 summary.json 의 `manager_build` 로 봅니다
- 코어닷프린트의 판(태그)은 파일 SHA-256 으로 견주므로(새 판 · 수정판 모두) 번호가 낮아져도 그대로 업데이트됩니다. 드라이버 · 프로그램 항목의 판은 바뀌지 않습니다

## 설치 후: 코어닷 관리센터

- **한 창에서 관리**: 항목마다 설치된 판 · 프린터 연결 상태 · [열기] [인쇄 설정] [다시 설치] [삭제] · 제조사 도구 버튼
- **켤 때 시작 화면**: 관리센터 창 · 처음 설치를 열 때 코어닷프린트와 같은 그림을 1~5초 띄웁니다 (자동 확인 · 서비스 · /silent 에서는 안 띄움)
- **항목 [삭제]**: 확인을 받고 그 프로그램의 제거 프로그램 · 드라이버(pnputil) 로 지웁니다 — 다른 항목에 필요한 것(requires)은 지우지 않고,
  지운 것은 '업데이트 안 함' 으로 바뀌어 자동 업데이트가 다시 깔지 않습니다. 코어닷프린터는 exe 만 지우고 설정 · 중앙제어 데이터는 남깁니다
- **자동 업데이트**: 로그인 2분 뒤 · 3시간마다 확인해서 **설치되어 있는 것만** 묻지 않고 새 버전으로 바꿉니다 (알림 창 없음)
  - 최근 10분 안에 들어온 인쇄 작업이 있으면 다음 확인 때로 미룹니다
  - 항목마다 자동 업데이트 · 알림만 · 업데이트 안 함 을 고릅니다. 알림 창은 하루에 한 번만 뜹니다
  - 설치 안 한 것 · 목록에 새로 추가된 것은 알리지 않습니다 — 관리센터 창에서 [설치] 하면 그때부터 자동 업데이트 대상
- **관리자 확인 없이 설치**: 설치는 SYSTEM 권한의 작업(`\CoreDot\Installer`)이 합니다
- **스스로 업데이트**: 관리센터 새 판도 같은 방식으로 저절로 바뀝니다. 같은 판 번호로 다시 낸 **수정판**(catalog.json 의 판은 같고
  `sha256` 이 다름)도 '1.0.0 (수정판)' 으로 바뀝니다 — 목록의 `build` 가 이 PC 의 빌드보다 앞이면 내리지 않고, 같은 파일로 3번 실패하면 하루 쉽니다
- 문제 해결: 인쇄 대기열 비우기 · 프린터 설정 · 로그 폴더 · **[USB 에서 설치]** · **로그 내보내기** (바탕 화면에 zip — 관리센터 · 서비스 · 코어닷프린터 로그, 판 기록, 목록, 설정, PC 정보 · 프린터 · 디스크. 토큰 · 연결 키 · 비밀번호는 \*\*\* 로 가림)
- 창 위에 **PC 이름 · Windows 판 · 랜 IP**
- **코어닷프린터 [이전 버전으로]**: 업데이트 때마다 바꾸기 전 exe 를 `CoreDotPrinter.prev.exe` 로 두고(판 · SHA256 은 `version.txt` 의 `prev_tag` · `prev_sha256`) 되돌릴 수 있습니다. 되돌리면 문제 있던 파일의 SHA256 을 `version.txt` 의 `rolled_back_sha256` 에 적고 업데이트 방식은 그대로 둡니다 — 자동 확인 · 관리센터는 최신 릴리스 파일의 SHA256 이 그것과 같을 때만 건너뛰고(창에 '새 버전 … 건너뜀'), 다른 파일(고친 판)이 나오면 그 표를 지우고 평소처럼 업데이트합니다. 자동 업데이트로 다시 켠 새 버전이 60초 안에 꺼지면 저절로 이전 버전으로 되돌립니다 (같은 방식)
- **[키오스크 설정]** (항목마다 지금 상태 · 경고 · [되돌리기]):
  - 절전 · 화면 꺼짐 끔 — 전원 계획(AC)의 화면 · 절전 · 최대 절전 '안 함', USB 선택적 절전 끔 (SYSTEM 서비스)
  - 행사 중 업데이트 재시작 막기 — 정책 `NoAutoRebootWithLoggedOnUsers=1` · `SetActiveHours` 6~24시, 설정 앱의 사용 시간 6~24시, '사용 시간 자동 조정'(`SmartActiveHoursState`) 끔, [7일 멈추기] = 설정 앱의 '업데이트 일시 중지' 값 (Windows 11 의 `PauseUpdatesStartTime` 포함, SYSTEM 서비스 — 7일에 한 번만, 이어서 35일을 넘기면 거절). `AUOptions` 는 건드리지 않습니다 (4 = 예약 설치는 오히려 정해진 시각에 설치 · 재시작을 강제). **한계**: Windows Home 은 `HKLM\Software\Policies` 의 업데이트 정책을 따르지 않아 재시작 막기는 적용되지 않고 사용 시간 · 일시 중지만 됩니다. 사용 시간은 18시간이 최대라 0~6시에는 재시작할 수 있습니다. 회사 그룹 정책(도메인)이 있으면 그것이 이깁니다
  - 알림 끄기 — 로그인한 사용자의 HKCU (`ToastEnabled=0` 등, 관리센터가 직접)
  - 자동 로그인 — [켜기] 는 관리센터를 관리자 확인(UAC)을 받아 `--autologon` 으로 한 번 띄우고, 그 창에 적은 비밀번호를 그 프로세스가 확인(LogonUser) 뒤 `LsaStorePrivateData("DefaultPassword")` 로 바로 넣습니다 (요청 파일 · 명령줄 · 로그를 거치지 않음, 평문 `Winlogon\DefaultPassword` 는 지움). 순서: 켜기 전 `AutoAdminLogon` · `DefaultUserName` · `DefaultDomainName` · `AutoLogonCount` 를 적어 두고 → LSA → 이름 · 도메인 → `AutoAdminLogon=1` 은 맨 끝, 중간에 실패하면 적어 둔 값으로 되돌림. Windows 11 의 'Windows Hello 로그인만 허용'(`PasswordLess\Device\DevicePasswordLessBuildVersion=2`)이 켜져 있으면 자동 로그인이 무시되므로 창에 알리고, 체크하면 함께 끕니다. 끄기는 서비스가 LSA 비밀까지 지우고 적어 둔 계정 값 · Windows Hello 설정을 되돌립니다 (켜기 전에도 자동 로그인이 켜져 있었으면 그 비밀번호는 남아 있지 않으므로 꺼 둠)
  - 코어닷프린터 중앙 주소 — 코어닷프린터 설정(`%LOCALAPPDATA%\CoreDotPrinter\config.json`, 못 쓰는 PC 는 exe 옆)의 `central_url` 한 칸만 고칩니다 (나머지는 글자 그대로, 고치기 전 사본 `config.json.manager.bak`). 켜져 있으면 닫고 저장한 뒤 다시 켭니다
  - 서비스는 `.kio` 요청 파일의 `action: kiosk` 와 정해 둔 id(`power.set` · `power.undo` · `wu.set` · `wu.undo` · `wupause.set` · `wupause.undo` · `autologon.undo`) 하나만 받습니다. 바꾸기 전 값은 `ProgramData\CoreDot\kiosk-backup.json` (관리자만 쓰기)
- **받기**: 받기 전에 디스크 공간을 봅니다 (파일 크기 × 2 + 500MB — 받을 드라이브와 ProgramData 드라이브). 끊기면 2 · 5 · 15초 쉬고
  이어서 3번 더 (HTTP Range — GitHub 릴리스도 됨), 다음에 다시 받을 때도 받다 만 `.part` 에서 이어 받습니다. 끝나면 SHA256 확인, 틀리면 지움
- **시계 맞추기**: 하루 한 번 서비스가 w32time 을 '자동' · 켜기, NTP 서버 `time.windows.com` · `time.google.com`, `w32tm /resync`
  (도메인 PC 는 서버 설정을 건드리지 않음). 1시간 넘게 틀리면(w32time 은 15시간쯤 넘게 틀린 시계를 거절한다) 먼저 NTP 로 잰 값으로 `SetSystemTime` 을 한 번 — 두 NTP 서버가 10초 안으로 맞을 때만, 사용자가 적은 시각은 받지 않음 (`MaxPos/NegPhaseCorrection` 은 건드리지 않음). 시계 차이는 NTP(UDP 123, `time.windows.com` · `time.google.com`)를 직접 물어 가운데 값, 안 되면 `www.google.com` · `www.microsoft.com` 의 HTTP Date(HEAD, 캐시 없이 — ±1초, 5초 아래는 '맞음'). 관리센터 창 위 둘째 줄에 시계 차이 (1분 넘으면 주황). 사용자 쪽에서 부르는 시계 맞추기 · 요약 새로 고침은 10분에 한 번만
- 제거: 제어판 › 프로그램 › **코어닷 관리센터** (드라이버 · 프로그램 · 코어닷프린터는 남김)

## 인터넷이 안 되는 곳: USB 설치

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-offline.ps1 -Out E:\     # E:\CoreDotOffline (GitHub main 의 catalog.json 기준)
#   -Items idp-smart32,dotnet-desktop-9   일부만 · -NoPrinter   코어닷프린터 빼기 · -Catalog <파일>   다른 목록
```

`CoreDotOffline\` = `catalog.json` · `packages\<파일>` (catalog 의 url 이름 그대로) · `CoreDotSetup.exe` · `CoreDotPrinter-<tag>.exe` + `printer.json {tag, sha256, size}`.
모든 파일은 만들 때 SHA256 을 확인합니다. 키오스크에서 USB 의 `CoreDotOffline\CoreDotSetup.exe` 를 실행하거나 관리센터 **[USB 에서 설치]** →
관리자 확인. 처음 설치 중 인터넷이 안 되면 USB 설치 파일(이동식 드라이브 맨 위 또는 exe 옆)를 쓸지 묻습니다. 창 없이: `--setup /silent /offline`.

USB 를 꽂은 사람이 아무 목록이나 넣을 수 있으므로:
- **SYSTEM 서비스는 USB 를 절대 보지 않습니다.** 관리자가 직접 연(UAC) 설치 창에서만 씁니다. 받아 둔 목록(`ProgramData\CoreDot\catalog.json`)도 USB 목록으로 덮어쓰지 않습니다
- 인터넷이 되면 GitHub 목록이 기준 — USB 파일은 그 SHA256 과 같을 때만 '받기 대신 복사' (USB 목록은 쓰지 않음)
- 인터넷이 안 되면 이 PC 가 전에 GitHub 에서 받아 둔 목록과 id · SHA256 · 크기가 같은 항목만 '확인됨'. 나머지(새 PC · 다른 판 · 코어닷프린터)는
  관리자에게 이름 · SHA256 을 보여 주고 **[예]** 를 받아야 설치 (기본은 [아니요], `/silent` 는 확인된 것만). 관리센터 자신은 USB 목록으로 바꾸지 않습니다
- 파일은 복사한 뒤 SHA256 을 다시 확인하고 SYSTEM · 관리자만 쓰는 cache 에서 실행합니다

## 프로그램 추가 · 업데이트 (관리자용)

모든 PC 는 `main` 브랜치의 **`catalog.json`** 을 봅니다. 이 파일을 바꿔 푸시하면 3시간 안에 그 항목이 깔린 키오스크가 저절로 업데이트합니다 (새로 추가한 항목은 각 PC 에서 직접 설치해야 깔립니다).

```powershell
# 1) 설치 파일 넣기 (git 에는 안 올라감)
#    드라이버: drivers\<id>\  — 드라이버가 깔린 PC 에서 tools\export-drivers.ps1 로 꺼낼 수 있음
#    프로그램: extras\<파일>.exe
# 2) 새 프로그램이면 catalog.json 의 items 에 항목 추가 (아래 예시)
# 3) 묶어서 올리고 catalog.json 채우기 (판 번호 · 주소 · SHA256 · 크기 자동)
powershell -ExecutionPolicy Bypass -File tools\publish-packages.ps1 -Upload
# 4) git commit catalog.json → git push
```

`catalog.json` 항목 예시:

```json
{ "id": "logitune", "name": "Logi Tune", "kind": "exe",   // "app" 은 exe 와 같지만 옛 번호 관리센터 1.0.5 이하에는 안 보임
                                                         //  (아래 옛 번호 1.0.6+ 기능이 꼭 필요한 항목은 app 으로 — 옛 판이 잘못 깔지 않게)
  "source": "extras/LogiTuneInstall.exe",
  "args": "/quiet /norestart",            // 창 없이 설치하는 인자 (설치 파일 종류마다 다름)
  "detect": "Logi Tune",                  // 제어판 프로그램 목록(HKLM, 숨은 항목 제외)에 보이는 이름 (설치 여부 · 판 확인)
                                          //  * 는 아무 글자나 (예: "Evolis Premium Suite 2*", "Microsoft Windows Desktop Runtime - 9.* (x64)")
  "uninstallFirst": { "path": "...\\unins000.exe", "args": "/VERYSILENT" },  // (선택) 깔려 있으면 설치 전에 옛 판을 조용히 지움 —
                                          //  설치 프로그램이 옛 판 제거 창을 띄워 멈추는 경우 (예: SMART Utility) (옛 번호 1.0.6+ · 새 번호 1.0.0 부터는 모두)
  "rebootCodes": [500],                   // (선택) '설치됨 · 재부팅 필요' 로 볼 종료 코드 — 3010 · 1641 은 기본
  "requires": ["dotnet-desktop-9"],       // (선택) 먼저 깔려 있어야 하는 항목 id — 없으면 저절로 먼저 설치 (옛 번호 1.0.6+ · 새 번호 1.0.0 부터는 모두)
  "children": [{ "process": "SMART_Agent-Setup",   // (선택) 설치 프로그램이 조용히 옵션 없이 띄우는 하위 설치 프로그램 —
                 "args": "/VERYSILENT ..." }],     //  뜨면 복사해 두고 창을 닫은 뒤 이 인자로 다시 실행 (옛 번호 1.0.6+ · 새 번호 1.0.0 부터는 모두)
  "autostart": { "name": "SMART Agent", "path": "...",
                 "startupLink": "SMART Agent" },   // (선택) 사용자 '시작 프로그램' 폴더의 이 바로 가기는 지움 (HKLM Run 과 겹치지 않게)
  "open": "%ProgramFiles%\\Logitech\\LogiTune\\LogiTune.exe" }

{ "id": "epson-l8050", "name": "Epson L8050", "kind": "driver",
  "source": "drivers/epson-l8050",
  "inf": "e1wf1b0e.inf",                  // 드라이버 저장소에서 판을 찾을 INF 이름
  "printers": ["EPSON L8050 Series"],     // 인쇄 드라이버 이름 (상태 표시 · 인쇄 설정 버튼)
  "tools": [{ "label": "도구", "path": "..." }],
  "autostart": { "name": "Watchman",       // (선택) 로그인 때 켤 프로그램 — HKLM Run 에 적고, 설치 직후 사용자 화면에도 켬
                 "path": "%WINDIR%\\System32\\Watchman.exe" },    //  파일이 없으면 건너뜀 · 설치할 때마다 다시 맞춤 (옛 번호 1.0.6+ · 새 번호 1.0.0 부터는 모두)
  "wow64": ["Watchman.exe", "watch.dll", "cardprinter_*.prn"],      // (선택) System32 에 들어간 32비트 파일을 SysWOW64 에도 복사 —
                                                                     //  32비트 도구가 "watch.dll 이 없어서…" 로 멈추지 않게 (* 가능)
  "restart": [{ "path": "...", "args": "--tray" }] }                // (선택) 업데이트 전에 닫고 끝나면 다시 켤 프로그램 (없으면 autostart · open)
```

`version` · `url` · `sha256` · `size` 는 `publish-packages.ps1` 이 채웁니다. 관리센터는 **SHA256 이 맞는 파일만** 설치합니다.

### 관리센터 새 판 내기

```powershell
# 새 판: src\Program.cs 의 Version 을 올린 뒤 → 릴리스 v<판> 을 --latest 로 만들고 CoreDotSetup.exe · CoreDotCleanup.ps1(tools\정리.ps1) 를 올림
powershell -ExecutionPolicy Bypass -File tools\publish-manager.ps1 -Notes "바뀐 점"
# 수정판: 판 번호 그대로 → 있는 릴리스의 CoreDotSetup.exe 를 바꿔 올리고(--clobber) 본문 끝에 '수정판 <때> (빌드 <빌드>): <고친 점>'
powershell -ExecutionPolicy Bypass -File tools\publish-manager.ps1 -Patch -Notes "고친 점"
# 올린 뒤 확인(asset digest)에서 멈췄으면: 다시 빌드하지 않고 dist 의 그 파일로 이어 하기 (릴리스 파일이 다르면 다시 올림 → 확인 → catalog.json)
powershell -ExecutionPolicy Bypass -File tools\publish-manager.ps1 -Resume
git commit catalog.json; git push   # 직접 — 스크립트는 푸시하지 않음. → 모든 PC 의 관리센터가 새 판 · 수정판으로
```

- 빌드(`build.ps1`)는 컴파일하는 동안만 빌드 시각을 `src\BuildInfo.cs` 에 적고 끝나면 지웁니다 (`dist\CoreDotSetup.build.txt` 에도 적음). 없으면 `src\BuildStamp.cs` 가 빈 값으로 컴파일됩니다
- 올린 뒤 GitHub 의 파일 SHA-256(asset digest)을 이 빌드와 견주고, 맞을 때만 catalog.json 의 `manager` (`version` · `url` · `sha256` · `size` ·
  `series` · `build` · `signed`)를 고칩니다. `-Patch` 는 catalog.json 이 이미 같은 판 · 같은 series 로 그 릴리스를 가리킬 때만 됩니다
- gh 가 PATH 에 없으면 `C:\Program Files\GitHub CLI\gh.exe` 를 씁니다. gh 가 실패하면 그 말과 함께 멈추고, 빈 답은 몇 번 다시 읽습니다
- 올린 뒤 catalog.json 을 푸시하기 전까지 PC 들은 목록과 다른 파일을 받게 되는데, 관리센터는 이것(크기 · SHA256 불일치)을 실패로 세지 않고 다음 확인 때 다시 합니다
- 판 번호를 새로 시작하는 첫 v1.0.0 은 옛 v1.0.0~v1.0.7 릴리스 · 태그를 GitHub 에서 지운 뒤 `-Patch` 없이 냅니다

**코드서명** (지금은 인증서 없음 — 건너뜀): `build.ps1` 이 인증서가 있으면 signtool 로 서명 · RFC 3161 타임스탬프 (`tools\sign.ps1`).
- `$env:CODESIGN_PFX` (+ `$env:CODESIGN_PASSWORD`) 또는 `$env:CODESIGN_THUMBPRINT` (CurrentUser\My · LocalMachine\My 의 인증서 지문)
- 타임스탬프 `$env:CODESIGN_TIMESTAMP_URL` (기본 `http://timestamp.digicert.com`), signtool 은 `$env:SIGNTOOL` · PATH · Windows SDK 에서 찾음
- **한 번 서명한 판을 내면 계속 서명해야 합니다**: 서명된 관리센터는 서명이 없거나 · 유효하지 않거나 · 서명자(인증서 주체)가 다른 새 판으로 스스로
  바꾸지 않습니다. `publish-manager.ps1` 이 catalog.json 의 `manager.signed` · `signer` 를 적고, 서명 판 다음에 서명 없는 · 다른 서명자 판을 내려 하면 멈춥니다

## 구조

```
src\Program.cs     하나의 exe: 받은 자리에서 실행 = 설치, 설치된 자리에서 실행 = 관리센터,
                   --check = 자동 업데이트, --service = 백그라운드 설치(SYSTEM), --uninstall = 제거
src\Catalog.cs     catalog.json · 설치된 판 찾기 · 할 일 계산
src\Engine.cs      다운로드 · 검증 · 드라이버(pnputil) · 프로그램 설치, SYSTEM 서비스
src\ManagerUI.cs   관리센터 창 · 진행 창 · 설치/업데이트 공용(Updater)
src\SetupMode.cs   첫 설치 · 작업 스케줄러 · 바로 가기 · 제어판 · 예전 코어닷프린터 자리에서 옮겨 오기 · 제거
src\Common.cs      공용 (로그 · HTTP · 해시 · 코어닷프린터 업데이트)
src\Kiosk.cs       키오스크 설정 (절전 · 업데이트 · 알림 · 자동 로그인 — 계획 · 서비스 동작 · LSA)
src\KioskUI.cs     키오스크 설정 창 · 자동 로그인 창 (--autologon)
src\PrinterExtras.cs  코어닷프린터 이전 버전 · 중앙 주소, 로그 내보내기, PC 정보
src\Download.cs    받기 — 디스크 공간 · 이어 받기 · 다시 시도 · SHA256 · USB 에서 복사
src\Offline.cs     USB(오프라인) 꾸러미 찾기 · 믿을 수 있나 판단
src\TimeSync.cs    시계 맞추기 (서비스) · 시계 차이 재기
src\Signing.cs     Authenticode 서명자 확인 (스스로 업데이트)
src\Summary.cs     이 PC 요약 (summary.json · status.json) — 코어닷프린터가 중앙으로
src\BuildStamp.cs  빌드 시각 (build.ps1 이 컴파일하는 동안만 만드는 src\BuildInfo.cs 가 채움)
build.ps1          → dist\CoreDotSetup.exe (윈도우 기본 .NET Framework 4 csc, 설치할 것 없음)
tools\             publish-packages · publish-manager · export-drivers · make-offline · sign · 정리.ps1 (예전 설치 정리)
```

설치된 PC 에서:

| 자리 | 내용 | 권한 |
|---|---|---|
| `C:\Program Files\CoreDot\CoreDotManager.exe` | 관리센터 | 관리자만 쓰기 |
| `C:\ProgramData\CoreDot\` | 목록 · 받은 설치 파일 · 서비스 로그 | SYSTEM · 관리자만 쓰기 |
| `C:\ProgramData\CoreDot\requests\` | 관리센터 → 서비스 '이것 설치해 줘' (id 만) | 사용자 쓰기 |
| `C:\ProgramData\CoreDot\status.json` · `summary.json` | 서비스 상태 · 이 PC 요약 (아래) | SYSTEM 만 쓰기, 사용자 읽기 |
| `C:\CoreDotPrinter\` | 코어닷프린터 exe (사용자 권한으로 교체) | 사용자 쓰기 |
| 작업 스케줄러 `\CoreDot\Installer` · `\CoreDot\Check` | 설치(SYSTEM) · 확인(로그인 사용자) | |

보안: 서비스는 사용자에게서 **항목 id 만** 받고, 목록 · 파일은 직접 GitHub 에서 받아 SHA256 을 확인한 뒤 SYSTEM 만 쓸 수 있는 폴더에서 실행합니다.

### 이 PC 요약 (코어닷프린터 → 중앙)

서비스(SYSTEM)가 직접 만들어 `C:\ProgramData\CoreDot\summary.json` 에 쓰고, 같은 필드를 `status.json` 위에도 덧붙입니다 (기존 `request` · `done` ·
`reboot` · `error` · `items{id:{state,message}}` 는 그대로, `items[id]` 에 `name` · `version`(목표 판) 추가). 자동 확인(3시간마다)이 끝나면 고정
동작 `status` 를 부탁할 뿐 값은 넘기지 않고, 설치 요청이 끝날 때마다도 새로 씁니다.

| 필드 | 뜻 |
|---|---|
| `manager_version` | 관리센터 판 |
| `manager_build` | 그 관리센터의 빌드 시각 `YYYY-MM-DD HH:MM` (같은 판의 수정판 구별, 모르면 `""`) |
| `checked_at` | 만든 때 (ISO UTC, `2026-12-17T03:00:00Z`) |
| `check_result` | `ok` · `update` (깔린 것 중 새 판 있음) · `error` (목록 못 받음 · 마지막 설치 실패) · `running` (설치 중) — `check_error` 에 이유 |
| `pending_reboot` | Windows 재부팅 대기 또는 우리 설치가 재부팅을 요구한 뒤 아직 안 함 |
| `disk_free_gb` | ProgramData 드라이브 빈 공간 (못 읽으면 -1) |
| `clock_offset_s` | 시계 차이 초 (양수 = PC 가 빠름), 못 재면 null |
| `inventory` | `{id: {name, version(깔린 판·없으면 null), latest, state: ok·update·missing·error, message?}}` — catalog 항목 · `manager` · `coredotprinter` |

`_errors` · `_reboot_at` (밑줄)은 서비스 내부용입니다.
