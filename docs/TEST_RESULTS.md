# 테스트 결과 · 현재 기준선

R02 작업 실행일: 2026-12-30

## 빌드

- Debug: 성공, 최근 소스 기준 재확인 필요 여부는 마지막 로그에 기록
- Release: 성공, 경고 0 / 오류 0 (R02 추가 소스 빌드 후 기록)
- 자동 테스트: **37 통과 / 0 실패 / 0 건너뜀**
- 실계정: 연결하거나 사용하지 않음
- NuGet vulnerability audit 요청은 네트워크 source unavailable로 NU1900 경고를 출력했지만, 캐시된 패키지 restore/build/test는 성공

## R02 테스트 그룹 및 결과

| 그룹 | 검증 조건 | 결과 |
|---|---|---|
| 시간 입력 | 허용된 7형식, 잘못된 시각 4종 | 통과 |
| TSV 파싱 | quote, 탭, 내부 줄바꿈, 잘못된 시간 all-or-nothing | 통과 |
| 붙여넣기 planner | 기존 10행에 1/10/30/100, 중간 시작, 마지막 시작, 100 초과, 예약행 충돌 | 통과 |
| SQLite 예약 | migration idempotence, recipient snapshot, 취소 및 동일 행 중복 제약 | 통과 |
| Dispatcher | 여러 탭 due reservations claim, 동시 claim 중복 차단 | 통과 |
| Persistent queue fair order | 100/10/5 대상 세 탭 RR, 같은 ChatId는 앞 작업 뒤에 claim | 통과 |
| 공통 worker | immediate + scheduled를 dispatcher/sender 동일 경로로 Mock 완료 | 통과 |
| 재시작 복구 | 과거/미래, UTC offset normalization, Running Sent/Failed/Sending/Pending 분류, 100 past+100 future | 통과 |
| 절전 복귀 repository path | overdue만 Elapsed, future는 Pending 유지 | 통과 |
| RowId 예약 링크 | 같은 행 100회 취소 후 신규 ScheduleId 연결/영속화 | 통과 |
| Demo delete | 1/100/1,000/10,000건 삭제 전후, 부분 실패 잔존, 결과 미확인 | 통과 |
| Demo send failure | offline, 접근 거부, response lost | 통과 |

## UI 및 외부 검증 미실시

- WPF 창 직접 실행, 붙여넣기 조작, 예약 수정 버튼 등 화면 사용성 검증
- 실제 Windows suspend/resume 이벤트가 실행환경에서 작동하는지 확인
- 1366×768 / 1920×1080 및 100/125/150% DPI
- 10탭×100행, 1,000+ schedules 성능
- 실제 네트워크 단절/복구와 TDLib 서버 rate limit
- 실제 Telegram 발송·삭제·보호

이 테스트는 SQLite/Mock 및 worker integration 기준입니다. UI 검증 또는 Telegram 서버 검증 통과를 뜻하지 않습니다.
