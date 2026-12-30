# SQLite 데이터 모델

## 실행 데이터 테이블

| 테이블 | 설명 |
|---|---|
| `schema_migrations` | schema 적용 버전 기록 |
| `schedules` | ScheduleId/TabId/RowId/BatchId, 동결 메시지, UTC 예약 시각, 순서, 상태, 집계 |
| `recipient_jobs` | 예약별 ChatId 동결 대상, queue 및 대상 상태, 오류/처리 시각 |
| `app_settings` | 선택 탭 등의 key/value 설정 |
| `chats` | Demo/연결 대화방 기본 정보와 보호 상태 |
| `send_tabs` | 탭 ID, 표시 이름/순서, 기본 예약 날짜 |
| `message_rows` | RowId, order, content, state, ActiveScheduleId/ActiveBatchId/Revision |
| `tab_recipients` | 탭별 선택 대상 |

## R02 schedule columns

- `ScheduledAt`, `CreatedAt`, `DispatchedAt`, `CompletedAt`, `LastDispatchedAt`
- `RowOrder`, `IsImmediate`, result counts, state, error, optimistic version
- `recipient_jobs`: `QueuedAt`, `SendStartedAt`, `ConfirmedAt`, `status`, `error`
- Unique partial index: `schedules(tab_id,row_id)` where Pending or Running
- `recipient_jobs` unique `(schedule_id,chat_id)`

All reservation timestamps are normalized to UTC round-trip ISO text. UI reads `ScheduledAtLocal`. Startup first migrates older columns and UTC offsets, then marks past Pending as Elapsed, reconciles Running recipient jobs, and only afterwards starts workers.

`ListAsync` reads schedules and all recipient records in two queries to avoid per-schedule recipient N+1 calls.

## 범위 외 테이블

그룹/템플릿, operation history, settings sections, notifications, backup, delete jobs 및 protection schedules는 아직 없습니다. 현재 DB는 전체 통합 요구의 최종 스키마가 아닙니다.
