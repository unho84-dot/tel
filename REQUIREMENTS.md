# 요구사항 구현 현황

| 범위 | 상태 | 구현/남은 내용 |
|---|---|---|
| 기존 프로그램 분석·분리 | 구현 및 문서화 | `docs/01_Legacy_Analysis.md`; 기존 파일·세션·DB와 분리 |
| .NET 10 WPF/MVVM | 구현 및 빌드 검증 | Core/Infrastructure/Telegram/Scheduler/App 계층, DI, 비동기 |
| 포터블 win-x64 게시 | 구현 및 게시 검증 | self-contained `publish\TelegramBatchManager.exe`; `tdjson.dll`은 아직 없음 |
| Demo Mode | 부분 구현 | 1~500 가상 대화방; offline/요청 제한/권한/부분실패/응답유실; 1~10,000 가상 메시지 seed와 삭제 집계; 오류 모드 UI 미구현 |
| 일괄 발송 화면 | 부분 구현 | 탭, 메시지 행, 대상 선택, 직접/선택/전체 실행, 실패/미발송 대상 선택 재시도; 전체 UX·표 편집 기능 미완료 |
| 탭 데이터 독립성 | 부분 구현 | 탭/행/대상 영속 저장, ID 기반; 드래그 순서 변경·전체 복사/삭제 정책 보강 필요 |
| Excel 붙여넣기 | 부분 구현 및 테스트 | 1~3열 TSV, 시간·날짜 파싱; 모든 Excel 날짜/인용 셀 조합 검증은 미완료 |
| 시간 입력 | 구현 및 테스트 | 지정된 숫자/콜론 형식 파싱과 범위 검증 |
| SQLite 및 마이그레이션 | 부분 구현 | 예약/수신 작업/설정/채팅/탭/행/대상 스키마; 전체 요구 테이블은 미완료 |
| 로컬 중앙 스케줄러 | 구현 및 Mock 자동 검증 | Dispatcher/recipient queue/single sender, fair round-robin, same-chat order; 10탭 대량 부하는 미완료 |
| 지난 예약 복구 | 구현 및 자동 검증 | startup-before-worker, UTC normalize, Elapsed, resume expiry, Interrupted recipient statuses |
| 예약 관리 | 부분 구현 | 목록/취소/Elapsed에서 즉시 재등록, 알려진 실패/미발송 대상 선택 재시도; 예약시간 편집·일시정지·재개 필터 미완료 |
| 즉시/예약 공통 엔진 | 구현 및 Mock 자동 검증 | 두 종류 모두 같은 persistent recipient queue/worker 사용 |
| 현재 행 예약 연결 | 구현 및 저장소 자동 검증 | ActiveScheduleId/ActiveBatchId/Revision, 100회 취소/재등록, active row unique index |
| 긴급 중지·탭 일시정지 | 부분 구현 | global/tab pause DB 영속화 및 dispatcher/queue claim 차단; 전송중 요청 표시와 재시도 정책 미완료 |
| TDLib/API 로그인 | 미구현 | 현재 로컬 패키지에 TDLib/tdjson.dll 없음; DLL ABI·버전 확인 및 실제 JSON 인터페이스 연결 필요. 계정 인증/발송은 수행하지 않음 |
| 실제 발송·대화방 조회 | 미구현 | Mock 구현만 존재 |
| 보호 설정/보호 예약 | Mock 부분 구현 | 실제 Telegram 연동과 예약은 미구현 |
| 메시지 삭제 | Mock 부분 구현 | 실제 in-memory 메시지 제거와 성공/부분실패/미확인/잔존 계산; UI 미리보기/범위/재시도 및 실 Telegram 미구현 |
| 그룹·템플릿 | 부분 구현 | 그룹/슈퍼그룹 목록 및 Mock 보호 토글, SQLite 템플릿 CRUD/초안 행 적용; 전체 그룹 관리와 template import/export 미완료 |
| 작업 이력·알림 | 부분 구현 | 전용 예약/실행 결과 표와 하단 누적 로그; 필터·상세 대상·Windows 알림 미구현 |
| 환경설정·DPAPI | 부분 구현 | 현재 DEMO 모드/데이터 저장 위치 안내 및 전체 pause controls; 계정 설정, DPAPI, 백업/복원 미완료 |
| 백업·복원 | 미구현 | 검증·실패 시 원상복구 포함 필요 |
| 자동 테스트 | 부분 구현 및 검증 | 37개 통과; UI, 대량 부하, 실제 절전 이벤트/Telegram 검증 미완료 |
| 사용자 검증 체크리스트·화면 캡처·Review ZIP | 미구현 | 구현과 Windows UI 확인 뒤 작성 |

상태는 현재 실제 소스와 수행한 검증 범위만 반영합니다. Mock에서 구현된 기능을 실 Telegram 기능으로 간주하지 않습니다.
