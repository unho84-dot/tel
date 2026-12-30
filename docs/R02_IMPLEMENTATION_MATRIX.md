# R02 구현 현황

| 작업 | 결과 | 자동 검증 | 남은 확인 |
|---|---|---|---|
| R02-01 검토·백업·오류번호 복구 | 구현 | 기준 17 tests, pre-change source ZIP | 실제 UI 소스 전수 검증은 계속 필요 |
| R02-02 지난 예약 복구 | 구현 | 과거/미래, 100+100, UTC offset, Running 분류, resume repo path | 실제 Windows 절전 복귀 UI |
| R02-03 Excel 행 확장 | 구현 | 1/10/30/100 행, 시작 위치, 100 초과, 예약행 충돌 planner | Excel에서 DataGrid 직접 붙여넣기 |
| R02-04 현재 예약 연결 | 구현 | ActiveScheduleId 저장, 동일 행 100회 취소와 재등록 | 화면에서 드래그/이름변경 조합 |
| R02-05/06/09 즉시·예약 공통 queue 및 pause | 구현 및 자동 검증 | 3탭 100/10/5 RR, same-chat order, worker 통합, tab/global pause 영속 | 10탭 대량 부하, 현재 진행중 요청 UI |
| R02-07 오류 시뮬레이션 | 부분 구현 | Mock offline/access/response lost/partial, virtual delete sizes | UI에서 각 모드 선택/조작 |
| R02-08 동기 대기/N+1 | 구현 | source scan + ListAsync 통합 테스트 | 1,000+ schedules 성능 |
| R02-10 개인정보 | 소스 수정 | 이름/전화번호 패턴 검색 | R02 ZIP 내부 최종 scan |
| R02-11 Demo 강화 | 부분 구현 | 대화방 1~500, 메시지 seed ≤10,000, 삭제 결과 비교 | 장애 UI/세션복구 시뮬레이션 |
| R02-12 메시지 삭제 | Mock 부분 구현 | 성공/부분실패/미확인/잔존 계산 | 삭제 미리보기 UI, 재시도, 기간/대화기록 모드 |
| R02-13~14 전체 화면·디자인 | 미완료 | 해당 없음 | 화면/배율 및 키보드 검증 |
| R02-16 TDLib | 미구현 | DLL은 x64 PE 확인만 | 버전/API/ABI 검증과 연결 |
