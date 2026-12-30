# TBM-V2-R02 검증 결과

검증일: 2026-12-30

## Build/Publish

- `dotnet build TelegramBatchManagerV2.sln -c Debug --no-restore`: 성공 (0 warning, 0 error)
- `dotnet build TelegramBatchManagerV2.sln -c Release --no-restore`: 성공 (0 warning, 0 error)
- `dotnet test tests/TelegramBatchManager.Tests/TelegramBatchManager.Tests.csproj -c Release --no-build --no-restore`: 37 passed / 0 failed / 0 skipped
- `dotnet publish ... -r win-x64 --self-contained true`: 성공
- 로그: `docs/build-logs/debug.log`, `release.log`, `tests.log`, `publish.log`
- 실행 파일: `publish/TelegramBatchManager.exe`

## 검증 사례

| 이름/그룹 | 입력 조건 | 예상 | 실제 | 상태 |
|---|---|---|---|---|
| Schedule repository uniqueness | 같은 TabId/RowId 활성 예약 2건 등록 | 두 번째 DB insert 차단 | SQLITE constraint error를 UI가 중복 차단 문구로 처리 | 통과 |
| Startup 01/02 | 예약 09:00, 종료 기준 08:30, 재실행 10:00 | 자동 발송 0, Elapsed | `PrepareStartupAsync`에서 Elapsed, worker 시작 전에 정리 | 통과 |
| Startup future | 11:00 예약, 재실행 10:00 | 미래 예약 유지 | Pending 1 유지 | 통과 |
| Startup 03 | 과거 100 + 미래 100 | 과거 발송 0, 미래 100 유지 | Elapsed 100, Pending 100 | 통과 |
| Startup 04 | Sent 1, Failed 1, Sending 1, Pending 1 작업 재시작 | 각 대상 구분, 중복 재발송 0 | 1/1/1/1 집계, schedule Interrupted | 통과 |
| Time-zone legacy | +09 offset으로 저장된 과거 값 | UTC 비교에서 과거로 판정 | startup에서 UTC 정규화 후 Elapsed | 통과 |
| Resume path | overdue + future Pending | overdue만 만료 | repository resume expiration 테스트에서 1/1 분리 | 통과 |
| Existing database migration | R01 schedule/workspace schema와 +09 offset 일정 | 컬럼 보강, 데이터 유지, UTC 만료 | active schedule link/send timestamps 추가, 기존 row 보존 | 통과 |
| BUG-006 RR | A=100, B=10, C=5, 같은 due | A 전량보다 B/C가 먼저 기회 획득 | claim 순서 A/B/C/A | 통과 |
| Same chat sequence | 이전/이후 탭 작업에 공통 ChatId | 공통 방은 이전 예약 이후, 다른 방은 계속 처리 | 이전 작업 Sending 동안 후속 공통 방 차단, 별도 방은 처리 | 통과 |
| BUG-009 shared sender | immediate 2 recipients + scheduled 1 recipient | 모두 동일 worker 완료 | 3개 mock message 성공, schedule 완료 | 통과 |
| BUG-007 paste plan | 1/10/30/100행, 중간·마지막 행 시작, overflow, 예약 row | 계산 후 원자 적용 가능 판정 | 행 수/경합 planner 통과 | 통과 |
| BUG-008 row link | 같은 행 100회 예약 생성/취소 후 신규 작업 | ActiveScheduleId가 새 작업만 가리킴 | 100 cancelled + 현재 신규 link DB round-trip | 통과 |
| BUG-001~003 Mock delete | 1/100/1,000/10,000, partial, lost response | 실제 virtual count 변화와 잔존 집계 | 전량 제거 및 50/50 partial·unknown 구분 | 통과 |
| Mock send failures | Offline, AccessDenied, LostResponse | 실패/미확인 분리, duplicate resend 없음 | 각 DeliveryResult와 기록 확인 | 통과 |
| Pause/emergency stop | tab A pause, tab B due, global pause/resume | 해당 탭 dispatch 차단, global queue 차단, 해제 후 타 탭 작업 재개 | SQLite pause state에 따라 claim 차단/허용 | 통과 |

## 검증하지 않은 범위

- WPF 화면 클릭 및 Excel과 실제 DataGrid clipboard 조작
- 실제 sleep/resume event, 시간대 변경 및 시스템 시각 수동 변경
- 실제 인터넷 단절/복구 및 TDLib 응답 의미
- 10탭×100행 전체 scheduler 통합, 1,000+ schedule 화면 성능
- 실제 Telegram 계정/서버 동작

모든 테스트는 로컬 SQLite와 Mock 데이터를 사용했습니다.

## 2026-12-30 재확인

- Build.cmd Debug 재시도: 실패. NuGet restore가 api.nuget.org 연결을 차단당해 NU1301 발생.
- 로컬 .tools dotnet10로 build -c Debug --no-restore 재시도: 실패. 기존 restore assets에 NU1301 오류가 기록되어 있어 컴파일 단계로 진입하지 못함.
- 위 실패는 코드 컴파일 실패 판정이 아니며, 이전에 수행한 성공 빌드와 37개 테스트 기록은 유지함. 현재 환경의 네트워크/패키지 복원 제한으로 새 확인을 완료하지 못함.
- 기존 publish/TelegramBatchManager.exe 실행 확인: 프로세스가 3초 후에도 살아 있음. 화면 조작과 시각 검증은 수행할 수 없어 UI 검증 완료로 간주하지 않음.

## 실행 오류 재현 확인

- 기존 기본 데이터 경로로 실행할 때 사용자가 보고한 .NET 오류가 발생하는 것으로 확인됨.
- 별도의 빈 TBM2_DATA_ROOT를 지정해 실행했을 때 MainWindow 제목이 표시되고 프로세스가 응답함.
- 기존 LocalAppData 데이터는 보존하고, Release용 Start.cmd가 별도 경로 %LOCALAPPDATA%\TelegramBatchManagerV2-Release 를 사용하도록 변경함.
- 직접 EXE를 실행하면 기존 기본 데이터 경로를 계속 사용함. 우선 배포본의 Start.cmd로 실행할 것.
- 기존 DB의 정확한 손상/스키마 원인은 아직 확인하지 못함. 새 경로 실행 성공은 Mock 모드 UI 실행만 확인한 것임.

## 사용자 화면 확인

- 사용자가 Start.cmd 실행 후 제공한 화면에서 메인 WPF 창, 일괄 발송 표, 샘플 대화방, 시스템 로그 영역이 표시됨.
- DEMO MODE 배너가 보이며 실제 Telegram 계정 미연결 상태임.
- 현재 화면 크기에서 메인 UI 렌더링 확인. 1366x768/1920x1080 및 Windows 배율별 레이아웃 검증은 미완료.

## 2026-12-30 R02-A 후속 재검증

- 최신 Release 빌드: 성공, 경고 0/오류 0.
- 최신 Release 테스트: 통과 39, 실패 0, 건너뜀 0. NuGet 취약성 조회는 네트워크 미연결로 NU1900 경고가 출력됨.
- 최신 win-x64 게시: 성공.
- 격리 데이터 루트로 게시 EXE 실행: 프로세스 응답, 메인 창 핸들 생성, 제목 `Telegram Batch Manager V2 · DEMO MODE` 확인. 사용자 기본 DB는 수정하지 않음.
- BUG-017 실제 절전/복귀 이벤트, BUG-018 종료 확인창 조작 및 BUG-019 과거 예외의 원인은 아직 실제 검증하지 않음.
- 실제 WPF 캡처는 CopyFromScreen에서 `The handle is invalid` 오류. 실패한 결과 파일은 제거함.

### DbDiagnostic 실행 오류 · 2026-12-30
- 원인: 인수 없이 실행했을 때 사용법 예외가 처리되지 않음.
- 수정 및 검사: 실행 시 파일 선택 창을 열어 SQLite 복사본을 읽기 전용 검사하도록 변경. 이전 net10.0 산출물을 지우고 새 Windows 대상 Release 바이너리만 남김. 빌드 성공, 격리 DB CLI 검사 integrity_check=ok / FK 0.

### BUG-019 원본과 사본 구분 / 최신 회귀

- 원본 DB는 81,920 bytes이며 SQLite header 확인. 검사 시 TelegramBatchManager process 0, WAL/SHM 없음.
- SQLite Backup API가 error code 14로 원본을 열지 못함. 원본 변경 금지 원칙에 따라 별도 static byte copy를 만들고 검사함: integrity `ok`, FK 0, schema v2, tables 8, schedule 0, active duplicate 0, tab 1, rows 10.
- static copy를 격리 루트에 한 번 더 복사해 앱 시작·WPF 렌더링 실행. 종료 코드 0; 격리 사본은 schema v4로 마이그레이션되어 컬럼 누락 0, integrity `ok`, FK 0, tab 1, rows 10. 기존 원본은 마이그레이션하지 않음.
- 이 결과로 과거 0xe0434352 원인을 확정할 수 없음. BUG-019는 미해결.
- 선택 실패 재시도 통합 저장소 테스트 포함 Release 자동 테스트 40/40 통과. NuGet audit 조회 경고 NU1900.
- `TBM_R02A_WPF_rendered.png`는 WPF `RenderTargetBitmap` 내부 렌더링이다. 실제 Windows desktop 캡처는 CopyFromScreen invalid handle로 미완료.

## 최신 R02-A 상태 요약 · 2026-12-30

- BUG-015 선택 실패/미발송 재시도 저장소/UI 경로와 Unknown 차단을 추가했다. 테스트 총 40개 통과.
- SQLite template CRUD, group list/protection controls, schedule history, settings/demo page를 추가했다. 실제 계정 연결 기능은 없음.
- Release publish 최신. 테스트 데이터 경로에서 메인/그룹/템플릿/이력/설정 화면 모두 `--capture-ui` RenderTargetBitmap 캡처 종료 코드 0으로 생성.
- 현재 R02-A 진척과 남은 항목은 `docs/R02A_PROGRESS.md` 전체 미완료 체크리스트 참조.

### 최신 재확인 · 2026-12-30 12:50
- Release build 0 warning/0 error. Release test 41/41 pass, 0 skipped; NU1900 is offline NuGet audit warning.
- Template create/list/delete, BUG-018 running/pause outstanding count coverage included.
- RenderTargetBitmap internal captures generated for main/group/template/history/settings. This is not Windows desktop capture.
- DbDiagnostic now prints table/column names but no DB contents. Original static copy schema v2 and isolated migration copy schema v5. Original direct SQLite open error 14; original unchanged.
- TDLib P/Invoke JSON transport scaffold builds. Native tdjson.dll absent, so native load and Telegram requests were not run; no account action occurred.
