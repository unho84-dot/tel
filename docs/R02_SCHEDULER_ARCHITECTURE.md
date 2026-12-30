# R02 예약 및 발송 구조

```text
SQLite schedules (Pending)
        │ 예약시각 도래: claim + DispatchedAt
        ▼
recipient_jobs (대상별 persistent queue, QueuedAt)
        │ round-robin: 탭 분산, 같은 ChatId 선행 순서 유지
        ▼
PersistentSendWorker (단일 sender, 700ms 간격)
        │ Sending / ConfirmedAt / Failed / Unknown
        ▼
ScheduleRepository 결과 집계 → UI가 주기적으로 상태 조회
```

`ScheduleWorker`는 due schedule을 한 건씩 Running으로 claim하고 실제 Telegram API를 호출하지 않습니다. `PersistentSendWorker`는 여러 탭의 recipient job을 골라 하나씩 전송합니다. Worker는 UI의 활성 탭을 읽지 않습니다.

즉시 발송도 `IsImmediate=true`, `ScheduledAt=현재 UTC`인 ScheduleRecord와 recipient jobs를 생성합니다. 예약 발송도 같은 표와 Worker를 이용합니다. 두 경로 모두 메시지 본문과 ChatId 집합을 등록 시점에 동결합니다.

대상 선택 순서는 최근 처리된 탭 다음 탭을 우선합니다. 같은 ChatId는 더 이른 ScheduledAt, RowOrder, CreatedAt 작업이 남아 있으면 뒤 작업을 claim하지 않습니다. 실제 전송은 단일 worker라 병렬로 Telegram 제한을 우회하지 않습니다.

## 시간과 복구

- DB에는 UTC ISO-8601 offset `+00:00`으로 기록합니다.
- 기존 ISO offset 시각은 시작 복구 트랜잭션에서 UTC로 정규화합니다.
- UI는 `ScheduledAtLocal`을 표시합니다.
- 복구가 끝나기 전 Host/Worker를 시작하지 않습니다.
- 시작 시 이미 지난 Pending은 Elapsed/NotSent로 바꿉니다. 미래 Pending만 dispatcher가 유지합니다.
- Running에서 `Sent`/`Failed`는 보존, `Sending`은 Unknown, 아직 Pending이었던 대상은 NotSent가 됩니다. Interrupted 이력은 자동 재전송하지 않습니다.
- Windows 절전 복귀는 지난 Pending을 Elapsed로 처리합니다.

## 저장된 시각

`schedules`: ScheduledAt, CreatedAt, DispatchedAt, CompletedAt, LastDispatchedAt, RowOrder.

`recipient_jobs`: QueuedAt, SendStartedAt, ConfirmedAt, 대상 ChatId, 상태, 오류 사유.

현재는 Mock 서비스이며 실제 network reconnect, TDLib result semantics, 서버 rate-limit을 검증하지 않았습니다.
