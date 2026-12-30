# 다음 세션 인계 · TBM-V2-R02-A

## 현재 작업 위치와 상태

- 대상: TelegramBatchManagerV2, 기존 R02 소스 보존, 기존 PowerShell 프로젝트 변경 없음.
- R02-A 작업지시와 HTML 기준 화면을 docs/r02a-reference/에 저장했다.
- HTML을 Edge에서 열었고 1420×886 참고 이미지를 생성했다.
- 변경 전 R02 검토 ZIP을 TelegramBatchManagerV2_R02A_PreChange_Checkpoint.zip으로 복사했다.
- BUG-014 핵심 SQL/재개 변경 및 회귀 테스트 완료. 테스트 38/38 통과.
- BUG-019 진단 로깅 추가. 격리 DB 복사본은 최신 코드에서 정상 migration 후 WPF 창을 표시. 원본 오류 원인은 확정되지 않았다.
- Debug와 Release build 성공, 0 warning/0 error. NuGet 취약성 조회 경고는 Release test에서 1건.
- 상세: docs/R02A_PROGRESS.md, docs/R02_TEST_RESULTS.md, BUG_TRACKER.md.

## 주의할 데이터

- 기본 DB의 격리 진단 사본은 diagnostics/manager-consistent-backup.db에 있다. 여기에는 사용자 데이터가 있을 수 있어 ZIP에 넣지 말 것.
- 원본 LocalAppData DB는 수정하지 말 것. SQLite Backup API 시도는 error 14, WAL/SHM 없음을 확인 후 사본을 확보했다.
- 사용자 screenshot에서 Start.cmd로 DEMO UI 표시 확인. 실제 계정/발송 검증 금지.

## 다음 실행 순서

1. 최신 source를 publish 임시 폴더로 빌드, diagnostic DB 사본으로 direct EXE/Start.cmd/Start-Demo.cmd의 경로 일관성 재현. 동일 모드에서 경로가 다른 원인을 수정.
2. BUG-014 100/1/1 탭 공정성 및 concurrency 테스트 추가.
3. BUG-015~018 구현/테스트.
4. HTML 디자인대로 WPF 주 화면 재구성. html screenshot 1420×886 기준과 실제 WPF 비교 캡처. 화면 캡처 API가 이 환경에서 실패하면 이유 기록하고 사용자 제공 실제 화면으로 주장 대체 금지.
5. 남은 예약/그룹/템플릿/이력/설정/삭제 기능, DPIs.
6. 마지막에만 R02A Review/Release ZIP 생성 및 개인정보 검사.

## 로컬 빌드

프로젝트 내부 NuGet 캐시 대신 상위 .tools/nuget-packages 사용:
- DOTNET_CLI_HOME=.. .toolsdotnet-home
- NUGET_PACKAGES=.. .tools
uget-packages
- dotnet restore TelegramBatchManagerV2.sln --source ...tools
uget-packages -p:NuGetAudit=false
- dotnet build TelegramBatchManagerV2.sln -c Debug/Release --no-restore -p:NuGetAudit=false
- dotnet test testsTelegramBatchManager.TestsTelegramBatchManager.Tests.csproj -c Release --no-restore -p:NuGetAudit=false

## 산출물
- 아직 R02A Review/Release ZIP은 생성하지 않았다. 기존 R02 ZIP은 최신 소스를 반영하지 않음.
- 기존 DB 진단 사본 및 사용자 데이터/세션은 최종 zip에서 제외한다.

## 최신 R02-A 상태 추가

- BUG-014, BUG-016 핵심 DB 처리, BUG-015 일반 중복 실행 차단을 구현했다.
- 최신 Release 테스트 39 pass / 0 fail. Release build 0 warning / 0 error.
- 최신 publish-r02a는 빈 DB 및 기존 v2 DB 격리 사본으로 창 표시 확인.
- WPF 시안 반영 1차: palette/button/datagrid, 7개 메뉴, 시계, 조건부 전체 재개, 4개 카드. 메뉴 4개는 placeholder다.
- 실제 WPF 캡처는 시스템 창 렌더링 API가 흰 이미지를 반환하여 미완료. 가짜 캡처는 보관하지 않았다.
- 다음 우선순위: BUG-015 전용 재시도, BUG-017, BUG-018, 본격 HTML UI 완성, 검증 캡처, final R02A ZIP.

## 2026-12-30 후속

- BUG-017: PowerModeChanged에서 절전 진입 시 저장된 전역 중지를 적용하고, 복귀 때 경과 예약 만료를 처리한 후 기존 전역 상태에 따라 재개한다. Windows 실제 절전 이벤트 실험은 아직 하지 않았다.
- BUG-018: 종료 경고가 Pending 외에 Running/Paused/Interrupted/Unknown 미발송·응답 미확인 대상을 포함하며, 가장 가까운 예약 시각을 안내한다.
- Start.cmd와 직접 EXE의 기본 LocalAppData 데이터 경로를 맞췄다. Start-Demo.cmd는 별도 demo-data 사용.
- Release 빌드/게시 성공. 격리 데이터에서 게시 EXE가 응답하고 DEMO MODE 메인 창 제목을 표시했다.
- Windows 캡처 API는 CopyFromScreen에서 invalid handle 오류. 실패한 결과는 보관하지 않았다.
- BUG-019과 TOOL-DBD-001을 분리. 원본 DB는 손대지 않았고, SQLite Backup API error 14 이후 원본에 WAL/SHM과 실행 프로세스가 없음을 확인하여 static copy를 read-only 검사했다. 해당 사본은 v2, integrity ok/FK 0. 그 복사본을 격리해 현재 앱에서 v4 migration과 창 렌더 성공. 원본 오류 원인은 아직 재현되지 않아 BUG-019 미해결.
- WPF RenderTargetBitmap 내부 캡처를 `docs/r02a-reference/TBM_R02A_WPF_rendered.png`에 저장했다. Windows 화면 캡처와 분리해 기록.
- BUG-015 선택 재시도 UI/repository path 추가. Failed/NotSent/Pending 중 terminal source와 함께 검증, Unknown은 제외. 자동 테스트 40/40, UI 클릭 수동 검증은 남음.
