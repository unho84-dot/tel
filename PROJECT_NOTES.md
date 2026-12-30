# Telegram Batch Manager V2 프로젝트 메모

## 프로젝트 격리

- 기존 프로젝트 `D:\Data\Documents\test\TelegramBatchManager` 보존
- 신규 프로젝트 `D:\Data\Documents\test\TelegramBatchManagerV2`
- 개발 및 테스트는 Mock Telegram Service만 사용. 실계정 작업은 하지 않음.
- 변경 전 R02 소스 백업은 `TelegramBatchManagerV2_R02_PreChange_SourceBackup.zip`

## 구조

- Core: 모델, 입력 검증 및 계약
- Infrastructure: SQLite schema/repository/workspace
- Telegram: Mock service 및 오류 시뮬레이션
- Scheduler: Schedule dispatcher와 PersistentSendWorker
- App: WPF/MVVM 사용자 화면
- Tests: xUnit unit/integration/regression tests

## R02 적용 상태

- 재시작 전에 지난 예약을 Elapsed로 전환하며 자동 발송하지 않음
- 시작 시 Running 작업을 recipient 별 결과로 나눠 Interrupted 처리; 성공/실패/결과미확인/미발송을 구분
- 절전 복귀 시 overdue Pending 예약을 Elapsed 처리
- 예약시각 UTC 정규화, UI 로컬 시간 표시
- 탭별 일시정지와 전체 긴급 중지 상태를 SQLite에 보존하고 dispatcher/queue claim 억제
- 즉시와 예약 작업을 SQLite recipient queue에 함께 넣고 단일 rate-limited sender로 처리
- Schedule dispatcher와 send worker 분리
- 여러 탭 fair selection 및 같은 ChatId의 이전 메시지 순서 보호
- ActiveScheduleId/ActiveBatchId/Revision 영속화, 동일 행 중복 active schedule DB 차단
- TSV Paste planner 선검증 및 batch edit 저장 억제
- WPF 초기화의 sync-over-async 제거, schedule List N+1 제거
- Mock 이름/번호 제거, 대량 가상 메시지 삭제 및 오류 모드 지원

## 현재 제한

- 실제 TDLib 로그인/발송/삭제/보호 연결 없음. 기존 tdjson.dll은 x64 PE이나 버전/ABI 미확인, 게시본에 포함하지 않음.
- 전체 R02 화면 요구(예약 수정, 일시정지, 긴급중지, 삭제 미리보기/재시도, 그룹/템플릿/이력/설정/백업)는 미완료.
- UI 직접 조작, 절전 실기기 이벤트, 10탭/1,000예약 성능은 미검증.
- 실제 Telegram 서버 결과/제한/권한 동작은 미검증.

최근 실행 결과는 `docs/R02_TEST_RESULTS.md`, 오류 기준과 수정상태는 `BUG_TRACKER.md` 참조.
