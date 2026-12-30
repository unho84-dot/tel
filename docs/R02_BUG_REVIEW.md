# R02 BUG-001~009 리뷰

| ID | R02 수정 판단 | 자동 검증 | 남은 한계 |
|---|---|---|---|
| BUG-001 | Mock delete가 메모리 데이터를 실제 변경하고 상세 건수 반환. 화면 미리보기/진행률 미완료 | Mock 서비스 검증 | UI 연결 확인 필요 |
| BUG-002 | 삭제 요청 성공만으로 완료 표시하지 않고 실제 남은 가상 메시지 수 확인 | 전체 삭제/응답 유실 | 실 Telegram 결과 확인 불가 |
| BUG-003 | 일부 실패 건을 남겨 잔존을 확인하고 실패/미확인을 분리 | 100 메시지 partial failure | 10,000 mixed permissions, retry UI 미완료 |
| BUG-004 | 중앙 dispatcher와 persistent queue가 탭 변경과 독립; 단일 sender | 3탭 RR, concurrency claim, same chat ordering | 전체 조합/장시간 부하 미완료 |
| BUG-005 | startup 전 UTC normalize/recovery; resume 시 overdue 만료 | 과거/미래/100+100/offset/recovery tests | 실제 Windows sleep event UI 미검증 |
| BUG-006 | schedule drain 방식 제거, 한 recipient씩 공정 배분 | A100/B10/C5 claim sequence | 실제 Telegram floodwait/backoff 설정 미완료 |
| BUG-007 | 행 확장 전 전체 범위와 예약 상태 검증 | paste planner edge cases | DataGrid clipboard 실사용 미확인 |
| BUG-008 | ActiveScheduleId/BatchId/Revision 저장 및 DB unique index | 100회 취소·재등록 persistence loop | 드래그 이동/Tab rename UI 조합 미검증 |
| BUG-009 | immediate/scheduled 동일 schedule schema 및 worker | worker integration | 실제 send response 및 retry policy 미완료 |

R02 범위 내 Mock/저장소는 자동 검증을 통과했습니다. 위 표의 미완료는 실제 Telegram 완료를 의미하지 않습니다.
