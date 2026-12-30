# Telegram Batch Manager V2

C# / WPF / .NET 10 기반 신규 프로젝트입니다. 기존 PowerShell 프로그램, TDLib 세션, 데이터베이스와 분리되어 있습니다.

## 현재 상태

현재 실행본은 **DEMO MODE**이며 Mock Telegram Service만 사용합니다. 가상 대화방으로 메시지 발송, 로컬 예약, 대화방 보호 변경, 내 메시지 삭제 흐름을 확인할 수 있습니다. 실제 Telegram 로그인·발송·삭제·보호 변경은 아직 연결되지 않았습니다.

R02-A 작업 중입니다. 최신 결과는 `docs/R02A_PROGRESS.md`를 확인하세요. win-x64 self-contained 게시본은 `publish\TelegramBatchManager.exe`입니다. Windows x64 환경에서 별도 .NET Runtime 설치 없이 실행하도록 게시했습니다. 게시본에는 현재 TDLib 네이티브 DLL이 포함되지 않았습니다.

## 실행

- `Start-Demo.cmd`: 격리된 `demo-data` 폴더를 사용하는 데모 실행
- `Start.cmd`: `%LOCALAPPDATA%\TelegramBatchManagerV2` 기본 데이터 폴더로 실행
- `Build.cmd`: Debug 빌드
- `Run-Tests.cmd`: 자동 테스트 실행
- `Publish.cmd`: win-x64 self-contained 게시

예약 및 작업 데이터의 기본 위치는 `%LOCALAPPDATA%\TelegramBatchManagerV2\data\manager.db`입니다. `Start-Demo.cmd`는 `demo-data`를 별도로 사용합니다.

## 문서

- `PROJECT_NOTES.md`: 현재 구조와 구현 상태
- `REQUIREMENTS.md`: 요구사항별 구현 현황
- `DEVELOPMENT_PROGRESS.md`: 진행 내역
- `docs/01_Legacy_Analysis.md`: 기존 프로그램 분석
- `docs/TEST_RESULTS.md`: 빌드·자동 테스트 결과 및 미검증 항목
- `docs/R02_TEST_RESULTS.md`: R02 개별 검증 조건/예상/실제 결과
- `docs/R02_SCHEDULER_ARCHITECTURE.md`: dispatcher/send queue 구조
- `TelegramBatchManagerV2_R02_Review.zip`: 코드·문서·로그 검토용
- `TelegramBatchManagerV2_R02_Release.zip`: 실행 배포용
- `docs/USER_GUIDE.md`: 데모 사용법
- `docs/DATA_MODEL.md`: SQLite 구조
- `NEXT_SESSION.md`: 다음 개발 순서
