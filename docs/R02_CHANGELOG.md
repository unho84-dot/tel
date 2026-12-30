# TBM-V2-R02 변경 내역

## 구현

- 예약 시작 복구를 worker 시작 이전으로 이동. UTC로 기존 시각을 정규화하고 이미 지난 Pending 예약은 Elapsed로 표시하며 NotSent 처리.
- Running 예약은 대상별 Sent/Failed/Sending/Pending 상태를 보고 Interrupted로 복구. 서버 응답이 불확실한 Sending은 Unknown, 시작하지 않은 대상은 NotSent로 남김.
- Windows 절전 복귀 이벤트에서 overdue 예약을 만료 처리.
- 예약 도래를 `ScheduleWorker`, 발송을 `PersistentSendWorker`로 분리.
- SQLite `recipient_jobs`를 persistent send queue로 사용. 탭별 round-robin, 같은 ChatId의 이전 예약 선행 처리, 단일 sender 700ms 간격.
- 즉시 발송과 예약 발송을 같은 schedule/recipient queue로 통합.
- `RowOrder`, ScheduledAt, DispatchedAt, QueuedAt, SendStartedAt, ConfirmedAt, CompletedAt 보관.
- 동일 TabId/RowId에 Pending/Running 작업 중복 등록을 partial unique index로 차단.
- RowId와 별개로 ActiveScheduleId/ActiveBatchId/Revision을 워크스페이스 DB에 보존.
- Excel 붙여넣기 전에 최종 행 수와 예약 행 충돌을 검사; batch 편집 중 행 자동 확장 및 DB 저장 반복을 억제.
- MainViewModel 동기 `.GetAwaiter().GetResult()` 제거; async 초기화 경로로 변경.
- 탭별 일시정지와 전체 긴급 중지를 SQLite에 저장하고 dispatcher/queue claim을 차단; 전체 재개는 탭별 pause를 유지.
- 예약 목록 recipient N+1 query를 일괄 조회로 변경.
- 지난 예약은 확인창에서 즉시 발송을 택할 때 새 작업으로 생성; 기존 Elapsed 이력은 유지.
- Mock 데이터에서 사용자 제공 이름과 전화번호 제거. 대화방 1~500 생성 및 가상 메시지 10,000건 seed, offline/limit/권한/부분실패/응답유실 모드 추가.
- Mock 삭제가 실제 메모리 가상 메시지를 지우고 예상/삭제/실패/미확인/잔존 건수를 반환.

## 남은 범위

- 실제 Telegram/TDLib 연결은 여전히 미구현.
- UI 직접 확인, 예약 편집, 전송 중 요청의 중지 후 상태 표시, 그룹/템플릿/이력/설정/백업, 삭제 미리보기 UI는 미완료입니다. 탭 및 전체 pause backend와 버튼은 있지만 화면에서 직접 검증하지 않았습니다.
- Windows Resume handler는 코드에 반영했지만 실제 절전 복귀 화면 검증은 미실시.
- 네트워크 복구 및 실제 Telegram flood limits는 Mock 테스트 범위 밖.
