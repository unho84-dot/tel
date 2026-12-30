# 개발 진행

## TBM-V2-R02 · 2026-12-30

### 기준선과 백업

- 코드 변경 전 Release 빌드 성공 및 기존 17개 테스트 성공
- 변경 전 코드·문서 소스 백업: `TelegramBatchManagerV2_R02_PreChange_SourceBackup.zip`
- 인증정보/DB/런타임 게시 폴더는 백업에서 제외

### 구현한 변경

- 시작 복구가 끝난 뒤 예약 서비스를 시작하도록 앱 초기화 순서 수정
- 과거 Pending → Elapsed/NotSent, Running은 대상별 Sent/Failed/Unknown/NotSent로 재집계
- DB 예약시간을 UTC로 정규화하고 화면은 로컬 시각 표시
- 탭/전체 pause 상태를 SQLite에 저장해 dispatcher 및 send queue claim 차단
- Windows 절전 복귀 시 overdue 예약 만료
- Schedule Dispatcher와 Persistent Send Worker 분리, recipient job 저장 및 fair round-robin
- 같은 대화방 선행 메시지 순서 보존, 동일 행 active schedule 중복 차단
- 즉시/예약 메시지 모두 동일한 DB/queue/sender 사용
- 행의 ActiveScheduleId/ActiveBatchId/Revision 저장, 취소 후 100회 재등록 검증
- Excel paste plan에서 기존 개수·붙여넣기 시작점·최종 행 수·예약 행 충돌을 미리 검사
- batch paste에서 row auto-expand/save 이벤트 억제
- UI 생성 시 `.GetAwaiter().GetResult()` 제거
- 예약 조회 N+1을 전체 recipient 단일 query로 수정
- Mock 개인/업무 이름 및 전화번호 제거, 1~500개 방 생성과 1~10,000 메시지 seed 지원
- Mock offline/요청 제한/권한 거부/부분 실패/응답 유실, 삭제 후 잔존 건수 계산

### 검증 결과

- Debug 솔루션 빌드: 성공, 경고 0 / 오류 0
- Release 솔루션 빌드: 성공, 경고 0 / 오류 0
- 자동 테스트: 37 통과, 0 실패, 0 건너뜀
- NuGet restore는 vulnerability source 네트워크 접근 불가 경고 NU1900이 있었고, 캐시 패키지 기준 테스트는 통과
- win-x64 self-contained publish 성공 (`publish\TelegramBatchManager.exe`)
- 검토 ZIP 52 files, Release ZIP 445 files 생성; 내용 경로 확인
- 실제 Windows UI/절전 복귀 및 실제 Telegram 계정은 미검증

## 남은 단계

- 예약 수정/일시정지/재개 UI 완성; 현재 구현된 탭/전체 pause 상태 표시와 실기기 확인
- 화면에서 Mock 오류 모드 선택, 삭제 미리보기/재시도
- 나머지 그룹/템플릿/이력/설정/백업 UI
- TDLib ABI와 실제 adapter
- DPI/UI 검증, 빌드 로그, R02 ZIP

