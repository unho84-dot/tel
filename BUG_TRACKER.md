# 버그 추적 · TBM-V2-R02

## 이전 R01 표 보존

R01 표에는 BUG-001~003 의미가 확정 사용자 오류와 다르게 기재되어 있었습니다. 감사 이력으로 원문을 보존하고, 아래의 R02 기준 표를 현재 관리 기준으로 사용합니다.

| R01 번호 | R01에 잘못 기재된 내용 | 처리 |
|---|---|---|
| BUG-001 | 예약 취소 후 실제 예약 발송 지속 | 확정 의미인 “메시지 삭제 버튼 클릭 시 무반응”으로 복구 |
| BUG-002 | Invalid chat identifier 취소 오류 | 확정 의미인 “삭제 완료 표시 후 실제 메시지 잔존”으로 복구 |
| BUG-003 | 발송 대상 전체 전달 실패 | 확정 의미인 “일부 메시지만 삭제되고 나머지 잔존”으로 복구 |
| BUG-004 | 다중 탭 예약 누락 | 동일 의미 유지, 재현 범위와 검증 상태 보강 |

## R02 기준 오류 목록

최초 발견 시점이 확인되지 않은 레거시 오류는 임의 날짜를 만들지 않았습니다.

### BUG-001 · 메시지 삭제 버튼 클릭 시 무반응

- 최초 발견: 레거시 프로그램 사용 중, 정확한 날짜 기록 없음
- 중요도: 높음
- 조건: 삭제 버튼 클릭 후 화면 정지 또는 무반응
- 원인: 기존 실행 흐름에서 실제 삭제 연결/비동기 예외를 확인할 자료 부족
- 수정 대상: `MainViewModel.cs`, `MockTelegramService.cs`, 향후 삭제 작업 서비스
- 조치: Mock 삭제 API가 실제 가상 메시지 목록을 변경하고 처리 건수·실패·미확인을 반환
- 검증: 버튼 클릭 UI 검증 미실시; 서비스 단위 처리 검증
- 상태: 부분 구현
- 추가 확인: 삭제 미리보기·진행률·취소·UI 오류 안내

### BUG-002 · 삭제 완료 표시 후 실제 메시지 잔존

- 최초 발견: 레거시 프로그램 사용 중, 정확한 날짜 기록 없음
- 중요도: 높음
- 조건: 성공 표시 뒤 대상 메시지가 남음
- 원인: 레거시 서버 응답과 실제 삭제 상태를 비교할 정보 부족
- 수정 대상: `MockTelegramService.cs`, 향후 Telegram 삭제 adapter 및 결과 processor
- 조치: Mock은 실제 가상 메시지에서 선택 대상만 제거하고 잔존 건수를 계산; 권한 실패/응답 유실은 성공으로 표시하지 않음
- 검증: Mock 1/100/1,000/10,000건 및 결과 유실 케이스 테스트
- 상태: Mock 처리 로직 구현 및 자동 검증 완료
- 추가 확인: 실제 Telegram 서버 권한·양측 삭제 응답 검증은 미실시

### BUG-003 · 일부 메시지만 삭제되고 나머지 잔존

- 최초 발견: 레거시 프로그램 사용 중, 정확한 날짜 기록 없음
- 중요도: 높음
- 조건: 대량 삭제 또는 일부 실패 중 잔존 건수 누락
- 원인: 레거시 페이지 조회·대량 삭제 집계 방식 미확인
- 수정 대상: `MockTelegramService.cs`, 향후 삭제 대기열·페이지 조회
- 조치: Mock 부분 실패에서 성공/실패/잔존 건수를 분리
- 검증: 100건 중 절반 실패 시 50건 잔존, 응답 미확인 별도 검증
- 상태: Mock 일부 구현
- 추가 확인: 10,000건 권한/페이지 오류 조합, UI 재시도, 실 Telegram

### BUG-004 · 다중 발송 탭 예약 발송 미실행 및 간섭

- 최초 발견: 이전 프로그램 다중 탭 사용 중, 날짜 기록 없음
- 중요도: 치명
- 조건: 같은/다른 시각, 중복/별도 대상, 여러 탭 동시 예약
- 원인: 기존 구조의 탭 종속 처리와 공용 UI 상태 결합 가능성
- 수정 대상: `ScheduleRepository.cs`, `ScheduleWorker.cs`, `PersistentSendWorker.cs`
- 조치: 중앙 dispatcher, SQLite 대상별 대기 작업, TabId/RowId/BatchId/ChatId 고정, 탭 라운드로빈, 동일 대화방 선행 작업 순서 보존
- 검증: 예약 중복 claim 차단, 3탭 A=100/B=10/C=5 공정 선택, 같은 대화방 순서, worker 통합 테스트
- 상태: Mock·SQLite 자동 검증 완료; 전체 조합은 부분 검증
- 추가 확인: 10탭×100행, 24개 조합, 앱 UI 및 실계정

### BUG-005 · 프로그램 재시작 후 지난 예약 자동 발송 위험

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 치명
- 조건: 종료/중단 시간 동안 예약시각 경과 후 재실행
- 원인: 시작 복구 전에 `scheduled_at <= now` Pending을 worker가 claim할 수 있었음
- 수정 대상: `ScheduleRepository.cs`, `App.xaml.cs`, `ScheduleWorker.cs`
- 조치: worker 시작 전에 UTC 기준 복구; 지난 Pending은 Elapsed/NotSent, Running은 대상별 Sent/Failed/Unknown/NotSent 재집계; Resume 이벤트에서 overdue Pending 만료; 즉시 발송 선택 시 새 ScheduleId로 재등록
- 검증: 과거 100 + 미래 100, 시간대 오프셋, 중단 작업, Resume 만료 테스트
- 상태: 자동 검증 완료
- 추가 확인: 실제 Windows 절전 복귀 이벤트 및 앱 UI 조작

### BUG-006 · 대량 예약 한 건이 다른 예약을 지연

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 높음
- 조건: 많은 수신자를 가진 탭과 뒤이어 도래하는 다른 탭
- 원인: 예약 하나의 모든 수신자를 순차 처리한 뒤 다음 예약을 선택
- 수정 대상: `ScheduleWorker.cs`, `PersistentSendWorker.cs`, `ScheduleRepository.cs`
- 조치: dispatcher와 sender를 별도 BackgroundService로 분리; persistent recipient queue; 탭 라운드로빈; 대화방 선행 작업 순서 유지; 단일 sender 700ms 간격
- 검증: 100/10/5 수신자 3탭 순환 선택, 동일 대화방 순서, 통합 worker 테스트
- 상태: 구현 및 자동 검증 완료 (Mock)
- 추가 확인: 실제 요청 제한값, 10탭/대량 부하, 배포 UI

### BUG-007 · 엑셀 붙여넣기 행 자동 확장 오류

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 높음
- 조건: 기존 행보다 많은 데이터를 붙여넣거나 기존 마지막 행을 넘어감
- 원인: 행 생성 전에 존재하지 않는 행 인덱스를 조회
- 수정 대상: `ExcelPasteParser.cs`, `MainViewModel.cs`
- 조치: 파싱·최종 행 수·최대치·기존 예약행을 먼저 검증하고, 그 다음 행 생성 및 일괄 적용; batch 편집 중 자동 확장/저장 이벤트 억제
- 검증: 1/10/30/100행, 시작 인덱스, 100 초과, 예약행 보호 계획 테스트
- 상태: 구현 및 핵심 단위 검증 완료
- 추가 확인: DataGrid에서 실제 붙여넣기·IME/Excel 날짜 형식

### BUG-008 · 취소 후 동일 행 재등록 시 과거 예약 상태 참조

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 높음
- 조건: 동일 RowId 예약 취소·재등록·앱 재시작
- 원인: TabId/RowId 첫 일치 예약을 현재 예약으로 간주
- 수정 대상: `Models.cs`, `MainViewModel.cs`, `ScheduleRepository.cs`, `WorkspaceRepository.cs`
- 조치: ActiveScheduleId/ActiveBatchId/Revision 저장; 상태는 현재 ScheduleId만으로 연결; partial unique index로 활성 행 중복 차단; 과거 이력 보존
- 검증: 100회 취소 후 신규 ScheduleId 연결 및 재시작 저장소 복원 테스트
- 상태: 구현 및 저장소 자동 검증 완료
- 추가 확인: 화면에서 직접 행 편집/이동 후 상태 표시

### BUG-009 · 즉시 발송과 예약 발송 엔진 불일치

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 높음
- 조건: 시간 없는 즉시 발송과 예약 발송
- 원인: ViewModel 직접 SendAsync와 예약 Worker 별도 경로
- 수정 대상: `MainViewModel.cs`, `ScheduleRepository.cs`, `ScheduleWorker.cs`, `PersistentSendWorker.cs`
- 조치: 두 입력 모두 Schedule/RecipientJob 생성; 동일 dispatcher·persistent queue·sender 사용; 메시지와 대상 스냅샷 고정
- 검증: immediate+scheduled를 동일 worker가 완료하는 Mock 통합 테스트
- 상태: 구현 및 자동 검증 완료
- 추가 확인: UI 실행과 실 Telegram

### BUG-010 · UI 스레드 동기 대기

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 높음
- 조건: MainViewModel 생성/예약 새로고침 중 `.GetAwaiter().GetResult()` 사용
- 원인: 비동기 DB/Telegram 호출을 UI 생성자에서 동기 대기
- 수정 대상: `MainViewModel.cs`, `App.xaml.cs`
- 조치: 명시적 `InitializeAsync`, async RelayCommand, 앱 시작 시 await 초기화
- 검증: 소스 전체 `.GetAwaiter().GetResult()` 0건, 빌드 통과
- 상태: 구현 및 정적 검증 완료
- 추가 확인: 데스크톱 UI 응답성

### BUG-011 · 예약 목록 수신자 N+1 조회

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 보통
- 조건: 예약 목록을 갱신할 때 예약마다 별도 수신자 query 수행
- 원인: ListAsync 내부 반복 query
- 수정 대상: `ScheduleRepository.cs`
- 조치: 예약 조회 1회 + 모든 recipient jobs 조회 1회로 변경
- 검증: 예약/대상 저장소 통합 테스트 통과
- 상태: 구현 완료
- 추가 확인: 1,000건 이상 성능 측정

### BUG-012 · 전체 Workspace 저장 반복

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 보통
- 조건: 각 row property 변경 시 전체 DB 삭제/재삽입 저장
- 원인: WorkspaceRepository 전체 스냅샷 저장 구조
- 수정 대상: `MainViewModel.cs`, `WorkspaceRepository.cs`
- 조치: 붙여넣기 중 반복 저장 억제, 최종 1회 저장
- 검증: 붙여넣기 planner 단위 테스트
- 상태: 부분 개선
- 추가 확인: Dirty state/debounce/변경 row upsert 및 1,000행 성능

### BUG-013 · Demo 데이터에 개인/실제 업무 이름 포함

- 최초 발견: R02 코드 검토, 2026-12-30
- 중요도: 높음
- 조건: Mock/검토 산출물에 사용자 스크린샷과 일치하는 이름·업무방명 존재
- 원인: 레거시 화면의 샘플 이름을 Mock에 복사
- 수정 대상: `MockTelegramService.cs`, 검토·게시 ZIP
- 조치: 일반적인 테스트 사용자/그룹/채널명으로 교체, 전화번호 제거
- 검증: 소스·문서 검색에서 확인된 문자열 0건; ZIP 재생성 전 재검색 예정
- 상태: 소스 수정 완료
- 추가 확인: R02 ZIP 내용 스캔

## R02-A 추가 오류

### BUG-014 · 중지된 탭의 공통 대상이 다른 탭의 큐를 차단

- 최초 발견: TBM-V2-R02-A 작업지시, 2026-12-30
- 재현 조건: A탭 X 예약을 중지하고 B탭에 X·Y 예약. 선행 Pending X 때문에 B의 X가 차단될 위험
- 수정: ScheduleRepository.ClaimNextRecipientAsync에서 중지된 탭의 Pending 선행 작업 제외; Sending은 순서 보호
- 재개: due Pending을 같은 transaction에서 NotSent 후 Elapsed, 일부 진행된 Running은 Interrupted로 전환
- 검증: A Pending / A Running 각각 B의 X·Y 처리, A 재개 후 자동 발송 차단
- 결과: 자동 테스트 38/38 통과
- 상태: 핵심 수정 완료, 추가 공정성·실 UI 검증 필요

### BUG-015 · 부분 실패/결과 미확인 작업 재실행 위험
- 발견: TBM-V2-R02-A 코드 검토 지시
- 수정/검증: 아직 미착수
- 상태: 미구현

### BUG-016 · 시간 경과 예약 반복 재등록
- 발견: TBM-V2-R02-A 코드 검토 지시
- 수정/검증: 아직 미착수
- 상태: 미구현

### BUG-017 · 절전/연결 복귀와 전송 경합
- 발견: TBM-V2-R02-A 코드 검토 지시
- 수정/검증: 아직 미착수
- 상태: 미구현

### BUG-018 · 종료 경고가 진행 중/중지 작업 누락
- 발견: TBM-V2-R02-A 코드 검토 지시
- 수정/검증: 아직 미착수
- 상태: 미구현

### BUG-019 · 기존 데이터 경로 시작 오류
- 발견: 사용자 제공 0xe0434352 화면
- 우회: 별도 TBM2_DATA_ROOT로 앱이 열린 사실 확인
- 격리 진단: 기본 DB 사본 integrity_check=ok, FK 위반 0, migration v2, 탭 1/행 10/예약 0/활성 중복 0. 최신 코드가 사본을 migration v3하고 WPF 창을 표시함.
- 수정: startup 예외를 처리해 단계와 예외형식/로컬 진단 위치 안내; 프로필 경로 민감 정보 치환. 최신 publish 및 직접 실행 경로 비교는 미완료.
- 원인: 과거 EXE의 정확한 예외는 재현되지 않아 미확정. BUG-019 해결 완료로 표시하지 않음.
- 상태: 진단 보강, 해결 미확정

## R02-A 추가 구현 상태 갱신

- BUG-015: 일반 실행 경로를 ActiveScheduleId + CanCreateJob 기반으로 변경해 기존 작업의 중복 재등록을 막는다. 실패/미발송 선택 재시도 UI는 남아 있음.
- BUG-016: schema v4 재등록 원본 링크 및 고유 인덱스, 트랜잭션 재등록 추가. 동시 20회 중 1회 생성 테스트 통과. UI 버튼 표시 확인은 남아 있음.
- BUG-017: 절전 진입/복귀 코드 추가. 절전 전 전역 중지 상태를 저장하고, 복귀 시 지난 예약을 만료 처리한 뒤 원래 상태에 맞춰 재개한다. 실제 Windows 절전/복귀 이벤트 테스트는 미실시.
- BUG-018: 종료 경고가 Pending만 보던 문제를 수정. Pending, Running, Paused, Interrupted, Unknown에서 남은 대상/결과 미확인 건을 합산하고 다음 예약 시각을 표시한다. WPF 수동 종료 경고 클릭 검증은 미실시.
- BUG-019: Start.cmd와 EXE 기본 데이터 경로를 통일했고, 최신 게시본을 격리 DB로 기동 확인했다. 옛 실행 오류의 원인은 확인하지 못했으므로 해결 완료 처리하지 않는다.
- 게시/검증: 최신 Release build 및 publish 성공. 격리 폴더에서 메인 창 제목·응답 확인. Release 자동 테스트 39/39 통과(원격 NuGet 취약성 조회 경고 NU1900 1건).
- WPF 캡처: CopyFromScreen API에서 invalid handle 오류. HTML 캡처만 기준 이미지로 유지하며 실제 WPF 비교는 미완료.

## 오류 식별 정정 · 2026-12-30

- **BUG-019**은 최초 보고된 `TelegramBatchManager.exe`의 0xe0434352 시작 실패만 가리킨다. `DbDiagnostic.exe`는 별도 보조 도구이며, 해당 도구 수정은 BUG-019 완료 근거가 아니다.
- BUG-019 원본 DB는 보존한다. 앞서 검사한 `diagnostics/manager-consistent-backup.db`는 기존 기본 DB에서 확보한 사본이며, 기존 DB와 구분해 기록한다. 최신 사본과 원본을 안전하게 다시 대조하기 전까지 기존 DB 데이터 마이그레이션 및 실제 프로그램 시작 지점 원인은 미확정이다.
- **TOOL-DBD-001**: DbDiagnostic 인수 없는 실행 오류. 파일 선택 후 읽기 전용 검사하도록 수정했고 Release 빌드 및 격리 DB 명령행 검사를 통과했다. BUG-019와 독립 관리한다.
- 화면 캡처는 WPF `RenderTargetBitmap` 내부 렌더링 캡처를 별도 구현 중이다. 이를 실제 Windows 화면 캡처로 표기하지 않는다.

### 2026-12-30 후속 상태

- BUG-015: 일반 재실행 차단 유지. 선택 재시도 UI 및 원자적 대상 검증을 추가했다. Failed/NotSent/Pending만 가능하고 Unknown은 제외한다. 자동 테스트 통과, 다이얼로그 수동 조작 검증은 남았다.
- BUG-019: 기존 원본 DB 검사/마이그레이션 원인은 미해결. SQLite Backup API error 14; sidecar/앱 프로세스 없는 시점에서 만든 별도 사본은 integrity ok, FK 0, v2. 해당 사본의 추가 격리 복사본만 현재 앱에서 v4 migration 후 시작/렌더링 성공. 원본에 쓰지 않았다.
- TOOL-DBD-001: 새 self-contained Windows 실행 파일로 인수 없이 실행 시 파일 선택을 제공하고, 읽기 전용 검사 결과 표시. 최신 standalone CLI도 복사본에 대해 검사 성공.
- WPF 내부 캡처: RenderTargetBitmap 파일 생성. 실제 Windows 화면 캡처는 CopyFromScreen 오류로 미실시.

## 2026-12-30 R02-A 추가 구현

- BUG-015: 예약 페이지에서 실패/미발송 대상 선택 재시도 UI를 열고, repository transaction이 source status와 each selected chat id를 다시 검사한다. Unknown은 화면과 transaction 양쪽에서 제외. payload는 원본으로 보존하며 새 schedule/batch id 생성.
- 다중 탭 회귀: 기존 3탭 100/10/5 대상 fair queue, same-chat order, persistent worker 통합을 재확인 범위로 유지. 신규 retry test 포함 전체 40/40 통과.
- 메뉴: 그룹/슈퍼그룹 상태와 Mock 보호 토글; SQLite 템플릿 CRUD 및 체크된 초안 행 적용; 별도 작업 이력 표; Demo/저장 위치 안내와 중지/재개 환경 설정 화면.
- HTML과 실제 Windows 화면 비교용 WPF 내부 RenderTargetBitmap 캡처를 main/group/template/history/settings에 생성. Windows CopyFromScreen은 invalid handle로 미완료. 두 캡처 종류를 구분하여 보관.
- TDLib native runtime은 현재 프로젝트의 로컬 NuGet cache/publish 폴더에 없어 미구현. 사용자 로그인/실제 Telegram 작업은 수행하지 않았다.
- BUG-019은 최초 TelegramBatchManager 오류 원인 미확인으로 열린 상태다. 기존 원본을 직접 마이그레이션하지 않았으며 사본 검사와 격리 복사본 migration만 수행했다.

- BUG-018 outstanding work computation now counts running/paused recipient jobs not yet final, not only elapsed/unknown counts; regression test added.
- Release 41/41 tests pass; full app build 0 warning/0 error.
- TDLib integration progress: native JSON client transport scaffold added in `TdJsonNativeClient`; runtime absent, not registered in DEMO app, no actual account/network call.
- Original TelegramBatchManager startup cause remains unknown; no prior startup diagnostic file or matching Windows application errors were present. Direct original DB open error14, static copy checks ok. Keep BUG-019 open.
