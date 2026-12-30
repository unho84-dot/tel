# TBM-V2-R02-A 진행 기록

## 입력 구분

- 사용자 직접 지시: 첨부 ZIP의 TBM_R02A_TASK.md와 TBM_R02A_UI.html 확인, BUG-014~019 우선, HTML 기준 WPF 디자인, Windows 실행·캡처 비교, 최종 Review/Release ZIP.
- 첨부 작업지시서: R02-A 세부 요구 및 테스트 기준. 기존 R02의 예약 안정성 기능을 유지한다.
- UI 파일은 로컬 Edge에서 열었고 1420×886 기준 화면을 headless Edge로 렌더링해 docs/r02a-reference/TBM_R02A_UI_reference.png에 저장했다.
- WPF 현재 화면은 사용자가 제공한 실행 캡처에서 HTML과 구조·스타일 차이가 확인됐다. 자동 WPF 화면 캡처는 이 실행환경에서 윈도우 화면 핸들 접근이 실패해 미완료다.

## 현재 코드 작업

### BUG-019 시작 오류

- 기본 LocalAppData DB의 복사본을 격리 폴더에서만 진단했다. DB integrity_check=ok, foreign_key_check=0, migration version 2, schedule 0, 탭 1, 메시지 행 10, 활성 중복 0.
- SQLite Backup API를 호출했으나 오류 14로 실패했다. DB 옆 WAL/SHM 파일이 없고 기본 DB 경로가 실행 중이 아닌 상태를 확인한 뒤, 원본을 변경하지 않고 바이트 복사본을 만들어 무결성을 읽기 전용 확인했다.
- 복사본을 R02 최신 코드의 격리 데이터 루트에서 실행하자 스키마 v3 마이그레이션 후 DEMO 창이 표시됐다. 따라서 DB 손상 또는 중복 활성 예약으로 원인을 확정하지 않았다. 과거 EXE 오류의 정확한 원인은 미확인이다.
- App startup 단계별 예외 포착 및 민감한 사용자 프로필 경로를 치환하는 로컬 진단 로그 기록을 추가했다. 실패 시 엔진 시작 없이 단계/예외 형식/진단 위치를 안내한다.
- Start.cmd는 배포 저장소를 별도 경로로 분리하고 direct EXE와 Start-Demo 경로 결정 비교는 미완료다.

### BUG-014 공통 대화방 중지 간섭

- ClaimNextRecipientAsync 선행 작업 조건에서 일시정지된 탭의 Pending을 선행 차단에서 제외했다. 이미 Sending 상태인 공통 대상은 순서 보호를 위해 계속 선행으로 취급한다.
- 탭 재개와 같은 DB transaction에서 지난 Pending 대상을 NotSent로 바꾸고 Elapsed 또는 Interrupted 처리해 자동 발송하지 않도록 했다.
- A(X) 중지 + B(X,Y)에서 A가 Pending인 경우와 Running인 경우를 함께 다루는 회귀 테스트를 추가했다. 기대: B의 X/Y 각 1회, A의 신규 발송 0회, 재개 후 A 자동 재발송 0회.
- 자동 테스트 총 38건, 실패 0건으로 통과했다.

## 최근 빌드/테스트

- NuGet 복원 스크립트의 프로젝트 내부 캐시 경로는 비어 있었다. 상위 작업공간 .tools/nuget-packages 로컬 캐시를 소스로 지정해 오프라인 복원 성공.
- Debug 빌드: 성공, 0 경고/0 오류.
- Release 빌드: 성공, 0 경고/0 오류.
- Release 테스트: 38 통과, 0 실패. NuGet 취약성 원격 조회 경고만 남음.
- 아직 최신 변경을 publish하지 않았으며 R02A Release ZIP을 만들지 않았다.

## 미완료 (다음 순서)

1. BUG-019 최신 코드를 publish하고 동일 백업 DB 복사본에서 direct EXE/Start.cmd/Start-Demo.cmd 경로를 비교한다. 사용자 원본은 계속 건드리지 않는다.
2. BUG-014 테스트를 활성 탭 공정성 A100/B1/C1 및 경합/재개 케이스로 확장한다.
3. BUG-015 재시도는 원본 recipient job 상태를 기준으로 구현한다.
4. BUG-016 elapsed 재등록을 DB 원자성/유일성으로 막는다.
5. BUG-017 전원 복귀 실행 허용 상태와 경합을 고친다.
6. BUG-018 종료 경고에 대기·진행·응답대기·중지 작업 포함; close 취소/완전 종료 처리.
7. WPF MainWindow를 HTML 시안 색·간격·상태 카드·7개 메뉴·65:35 작업 영역에 맞춰 변경한다. 실제 화면 비교 캡처를 확보한다.
8. 나머지 예약/그룹/템플릿/이력/설정/삭제 기능 및 다중 해상도 검증.
9. 최종 2개 R02A ZIP 작성, 파일목록·PII 검사·무결성 확인.

## 격리 산출물

- 변경 전 체크포인트: TelegramBatchManagerV2_R02A_PreChange_Checkpoint.zip.
- 기존 DB 진단 사본: diagnostics/manager-consistent-backup.db. 사용자 내용이 포함될 수 있어 ZIP에 넣지 않는다.
- tools/DbDiagnostic은 schema/상태·무결성을 개인정보 값 없이 점검한다.
- 실제 Telegram 계정 테스트/실제 발송은 수행하지 않았다.

## 후속 변경 업데이트 · 2026-12-30

- BUG-015 일반 실행은 ActiveScheduleId + CanCreateJob 조건으로 새 초안만 허용한다. 실패/미확인/완료/취소 이력은 기본 실행에서 재등록하지 않는다. 실패 대상을 선택하는 전용 재시도 화면은 남았다.
- BUG-016 schema v4에 requeued_from_schedule_id와 unique index를 추가했다. 원본 Elapsed 확인과 후속 작업/대상 snapshot 생성은 TryRequeueElapsedAsync 단일 DB transaction에서 처리한다. 20회 동시 요청에서 1건만 생성되는 테스트 포함.
- WPF 리소스에 시안 색·둥근 버튼·표 스타일을 반영하고, 상단 중복 DEMO 문구 제거, 실시간 시각, 전체 중지/재개, 7개 메뉴, 4개 상태 카드를 넣었다. 4개 메뉴는 기능 구현 중 안내 페이지다.
- Release 빌드 0 warning/0 error, Release 테스트 39 pass/0 fail. NuGet audit 원격 조회 경고 1건.
- 최신 publish-r02a는 빈 DB와 v2 스키마 DB 사본에서 각각 WPF 창을 표시했다. 사용자 원본 DB는 변경하지 않았다.
- BUG-018 종료 경고 기준을 예약 수만 보던 상태에서 예약 대기 및 발송 중/일시정지/결과 미확인/중단 미발송 대상 수로 확장했다. 가장 가까운 미래 예약 시각도 경고에 표시한다.
- BUG-017 절전 진입 시 기존 전역 중지 상태를 기억하고 전역 발송을 중지한다. 복귀 시 지난 Pending 예약을 Elapsed로 바꾼 다음, 절전 진입 전 중지 상태가 아니었던 경우에만 전송을 재개한다.
- Start.cmd와 직접 EXE는 동일 기본 LocalAppData 경로를 사용하고 Start-Demo.cmd는 격리 demo-data 경로를 사용한다. 출처 경로가 달라 보이는 문제를 줄였다.
- 최신 Release 빌드 및 게시 성공. 격리 데이터 경로에서 게시 EXE 실행, 응답 중인 메인 창과 `Telegram Batch Manager V2 · DEMO MODE` 제목 확인.
- 실제 WPF 화면 캡처는 CopyFromScreen에서 시스템 핸들 오류가 발생했다. 실패한 빈 캡처 파일은 삭제했다. HTML 렌더링 이미지는 보존했으며, 실제 WPF 비교 캡처는 남은 작업이다.
- 실제 WPF 캡처는 PrintWindow에서 흰 화면만 반환해 보관하지 않았다. HTML 참고 캡처만 저장됨.

## DbDiagnostic 실행 오류 수정 · 2026-12-30

- 확인된 원인: 인수 없이 `DbDiagnostic.exe`를 열면 기존 코드가 사용법 `ArgumentException`을 throw해 Windows 처리되지 않은 .NET 예외 창이 표시됐다.
- 수정: 인수 없이 실행할 때 SQLite 파일 선택 창을 열고 선택 파일을 읽기 전용 검사한다. 잘못된 인수는 예외 대신 사용법을 출력한다. 검사 중 예외도 처리해 형식만 안내한다.
- 이전 `net10.0` 빌드 산출물은 제거했고, 새 실행 파일은 `tools/DbDiagnostic/bin/Release/net10.0-windows/DbDiagnostic.exe`다.
- 도구 Release 빌드 성공(경고/오류 0). 격리 DB에 `--check`를 실행해 integrity_check=ok, FK 위반 0 확인.

## 오류 식별 정정 및 이어서 구현 · 2026-12-30

- BUG-019는 최초 `TelegramBatchManager.exe` 0xe0434352 오류다. 별도 도구 `DbDiagnostic.exe`의 인수 없는 실행 오류는 TOOL-DBD-001로 분리했다. 도구 오류 수정은 BUG-019 완료 처리에 사용하지 않는다.
- 이전 진단 결과는 기존 DB의 사본에서 나온 결과다: integrity_check=ok, FK 위반 0, schema version 2, 탭 1/메시지 행 10/예약 0/활성 중복 0. 최신 앱에서 해당 복사본의 migration v3 실행 후 UI가 열렸지만, 이는 원본 DB 검사나 최초 오류 원인 확인이 아니다.
- WPF 내부 렌더링 대체 캡처를 `--capture-ui <경로>`로 추가했다. RenderTargetBitmap 파일은 내부 렌더링 캡처로만 기록하며 Windows 화면 캡처와 별도 분류한다. 최신 코드 빌드 및 실제 생성은 다음 확인 단계다.
- 이어서 미완료 기능 구현을 계속한다. BUG-015 선택 실패 대상 재시도, 다중 탭 동시 예약 통합, 메뉴 4개, 엑셀 편집, TDLib 연결이 남아 있다. 실제 계정 동작은 실행하지 않는다.

## 2026-12-30 추가 DB/화면 검증 및 BUG-015 구현

### BUG-019과 DbDiagnostic 분리

- BUG-019은 `TelegramBatchManager.exe` 첫 시작 오류로 유지한다. `DbDiagnostic.exe` 인수 없음 오류는 TOOL-DBD-001이며 별도 해결했다.
- 원본 `%LOCALAPPDATA%\TelegramBatchManagerV2\data\manager.db`: 81,920 bytes, SQLite header 확인, 실행 중 TelegramBatchManager 프로세스 0, `-wal`/`-shm` 없음. 원본 파일 자체를 바꾸지 않았다.
- SQLite Backup API로 원본을 열 때 error code 14가 발생했다. 대신 프로세스와 sidecar가 없는 시점에 파일 사본 `diagnostics/manager-original-static-copy-20261230.db`를 만들고 읽기 전용 검사했다. 사본 검사: integrity `ok`, FK 위반 0, schema v2, 테이블 8개, schedules 0, 중복 활성 예약 0, tabs 1, message rows 10.
- 이 사본을 다시 격리 데이터 폴더에 복사해 현재 앱으로 시작했다. 게시 앱은 종료 코드 0으로 시작/렌더링했고, 격리 사본은 schema v4로 마이그레이션된 뒤 integrity `ok`, FK 위반 0, 테이블/행 수 유지 확인. 이는 기존 원본 자체의 마이그레이션 결과가 아니다.
- 현재 앱 시작 과정에서 예외가 다시 발생하지 않아 최초 `TelegramBatchManager.exe` 예외 위치와 원인은 미확정이다. BUG-019 해결 완료로 표시하지 않는다.

### BUG-015 부분 재시도

- 예약 상세에서 “대상 선택”을 열고 알려진 실패/미발송 대상만 체크해 재시도 요청할 수 있게 했다. 결과 미확인(Unknown)은 중복을 피하려고 목록에서 제외하고 저장소 트랜잭션에서도 거부한다.
- 새 재시도는 원본 예약 문구를 사용하되 새 batch/schedule ID와 선택된 수신자 snapshot으로 분리한다. 일반 전체/행 실행의 중복 방지 조건은 그대로 유지한다.
- Repository 회귀 테스트 추가: 성공/실패/미발송/응답미확인을 섞고 실패+미발송만 새 작업에 포함, 응답미확인 선택은 거절.
- WPF Release build 성공, Release 자동 테스트 40/40 통과. NuGet remote audit 경고 NU1900만 발생.
- 실제 UI에서 실패 다이얼로그 클릭 조작은 아직 수행하지 않았다. DEMO Mock에서는 실패 응답을 화면에서 손쉽게 선택하는 제어가 남아 있다.

### 캡처 및 화면 비교

- `--capture-ui <경로>`로 WPF `RenderTargetBitmap` 내부 렌더링 캡처 생성: `docs/r02a-reference/TBM_R02A_WPF_rendered.png`.
- 유형: **WPF 내부 렌더링 캡처**. Windows desktop 화면 캡처가 아니다. CopyFromScreen은 시스템 핸들 오류로 실패했으며 이를 실제 캡처로 대체하지 않는다.
- HTML 기준과 대조 시 7개 메뉴, 상태 카드 4개, 예약 입력/대상 표의 65:35 배치, 하단 최근 로그의 주요 틀은 반영됐다. 템플릿·그룹·이력·설정 페이지는 아직 구현 대상이며, 예약 페이지의 전체 필터/편집과 여러 DPI 검증도 남아 있다.

- 최신 self-contained DbDiagnostic 게시본: tools/DbDiagnostic/publish/DbDiagnostic.exe. 격리 DB 복사본 read-only 검사 성공.

## R02-A 전체 미완료 체크리스트 · 2026-12-30

| 항목 | 현재 상태 | 남은 작업 |
|---|---|---|
| BUG-014 | SQL 및 pause/resume 복구 회귀 테스트 통과 | 대규모 활성 탭 공정성 및 실 Windows 사용자 조작 확인 |
| BUG-015 | 선택 실패/미발송 재시도 경로 및 DB 검증 구현, Unknown 차단; 테스트 추가 | WPF 대화상자 수동 확인, 대량/복수 실패 UI 테스트 |
| BUG-016 | 원자적 elapsed 재등록과 중복 방지 테스트 완료 | 화면에서 상태 갱신 수동 확인 |
| BUG-017 | 절전 진입 전역 중지/복귀 만료 처리 코드 추가 | 실제 절전·복귀 및 이벤트 경합 테스트 |
| BUG-018 | pending/실행 중·응답 대기/일시정지/미발송 포함 종료 경고 및 회귀 테스트 | 각 상태의 종료 취소/완료 조작 테스트 |
| BUG-019 | 최초 TelegramBatchManager.exe 문제 미해결. 원본 보존, static 사본 검사 및 격리 사본 v2→v5 시작 성공 | 최초 환경의 예외 코드/시점 재현, 원본 DB 안전 백업 방식 확인 |
| 다중 탭 예약 | 3탭 round-robin, 같은 대화방 순서, worker 통합 자동 테스트 있음 | 10탭/100행 부하 및 사용자가 보고한 동시 예약 시나리오의 UI end-to-end 확인 |
| HTML/WPF UI | HTML 비교, 기본 발송·그룹·템플릿·예약·이력·설정 페이지 틀/일부 기능 반영. WPF 내부 RenderTargetBitmap 캡처 생성 | 디자인 상세 차이, 키보드/탭 drag·resize·DPI, 실제 화면 캡처 |
| 그룹 관리 | 선택 탭의 그룹/슈퍼그룹 및 보호 상태 표시/Mock 토글 | 그룹 생성·편집/정렬 및 실제 연동 |
| 템플릿 | SQLite CRUD 및 선택 초안 행 적용, CRUD 자동 테스트 | 미리보기·변수·가져오기/내보내기·수동 UI 검증 |
| 작업 이력 | 예약 결과 목록 표시 | 날짜/상태/대상 필터, 상세·삭제 정책 |
| 환경설정 | DEMO 모드/저장 안내, 전체 pause controls 표시 | 저장 가능한 설정, DPAPI, 백업/복원, 종료 알림 설정 |
| Excel 편집 | TSV 1~3열 Ctrl+V 경로와 parser 테스트 있음 | 직접 다중 셀 편집, 복사/잘라넣기/undo, 날짜 형식 조합/100행 한도 UI 검증 |
| TDLib | C JSON API P/Invoke transport scaffold, create/send/receive/destroy; 현재 로컬에 tdjson.dll/TDLib package 없음 | native binary/버전 확인, adapter auth/chat/send operations, 계정 없는 protocol smoke test |
| Release 산출물 | R02-A Review/Release ZIP 생성, clean entry scan 통과, Release ZIP 추출 실행 smoke 성공 | 기능 미완료 목록은 package status 문서 참조; 추가 구현/재패키징 가능 |

- 실제 Telegram 로그인, 발송, 메시지 삭제, 보호 변경은 수행하지 않았다.
- DB 산출물 `diagnostics/manager-original-static-copy-20261230.db`는 사용 데이터 포함 가능성이 있어 ZIP 제외 대상이다.

## 최신 진행 업데이트 · 2026-12-30 12:50

- Release build 0 warnings/0 errors; Release tests 41 passed/0 failed. NU1900 audit lookup warning은 NuGet 원격 서비스 연결 제한에 한정됨.
- template DB CRUD, selected-row apply를 구현하고 workspace test에 create/list/delete 검증을 넣었다. schema migration은 v5.
- BUG-018 outstanding 대상 계산을 수정해 Running/Paused의 pending/sending 작업을 RecipientCount - known terminal result로 포함하는 회귀 테스트를 추가했다.
- TDLib JSON native transport를 `TdJsonNativeClient`로 추가했다. C API create/send/receive/destroy P/Invoke와 native DLL 위치 점검만 구현했으며 현재 tdjson.dll이 없으므로 native load/TDLib requests는 미검증, 앱은 계속 Mock 전용이다.
- 다섯 화면의 WPF 내부 RenderTargetBitmap 캡처는 모두 생성됐다. Windows 실제 desktop screenshot과 구분한다.
- 최초 오류 분석: 기존 startup-error.txt 없음, Application log에서 TelegramBatchManager/DbDiagnostic 대상 1000/1026 오류도 없음. 기존 TelegramBatchManager.exe 원인은 계속 미확정.
- 현재 BUG-019 원본 DB를 SQLite read-only로 직접 열 때 native error 14가 발생한다. original static copy는 정상 검사됐고 v2 schema의 8개 테이블/column listing을 기록했다. 앱 migration은 원본이 아닌 격리 clone에서 v5까지 검증했다.

### DB schema details and package verification

- Original static copy v2 columns: `app_settings(key,value,updated_at)`; `chats(chat_id,name,kind,protected,username,phone)`; `message_rows(row_id,tab_id,row_order,is_selected,message,time_text,date_text,status)`; `recipient_jobs(recipient_job_id,schedule_id,chat_id,status,error)`; `schedules(schedule_id,tab_id,row_id,batch_id,message,scheduled_at,created_at,state,success_count,failure_count,unknown_count,error,version)`; `schema_migrations(version,applied_at)`; `send_tabs(tab_id,name,display_order,schedule_date)`; `tab_recipients(tab_id,chat_id,selected)`.
- Isolated clone after migration v5 includes new `message_templates(template_id,name,body,updated_at)` and added recipient job queue timestamps, active message row links, schedule row order/status timestamps/immediate flag/requeue source. Diagnostics recorded every table/column name without reading row values.
- `TelegramBatchManagerV2_R02A_Review.zip`: 65 entries, 482,371 bytes. `TelegramBatchManagerV2_R02A_Release.zip`: 448 entries, 65,198,362 bytes. Archive scan found no DB/session/log credential artifacts; Review also has no `bin`/`obj` caches.
- Release ZIP extracted to a clean workspace directory and its self-contained EXE started in an isolated data root; exit 0, WPF internal capture created, isolated DB created. No account access or Telegram operation.
