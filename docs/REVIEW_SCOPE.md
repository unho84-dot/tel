# R02 검토 패키지 범위

최종 파일 이름은 `TelegramBatchManagerV2_R02_Review.zip`입니다. 소스/테스트/문서/빌드 로그를 포함하고 bulky .NET runtime 게시 DLL은 제외합니다. `TelegramBatchManagerV2_R02_Release.zip`은 실행 게시본과 시작 스크립트만 담습니다.

현재 환경에서 WPF를 열어 화면 캡처를 얻지 못했습니다. 실제 UI 확인이 가능한 척하는 이미지나 목업은 넣지 않습니다. 화면별 미검증 목록은 `R02_USER_CHECKLIST.md`에 있습니다.

두 패키지 모두 기존 TDLib 세션, 사용자 데이터베이스, 전화번호, API hash, 인증 코드, 개인 메시지와 개인정보 로그를 포함하지 않아야 합니다. ZIP 작성 전 source/docs/publish 및 기존 생성 archive를 검사합니다.

현재 실행본은 Mock Demo입니다. R02 테스트가 통과했다고 해서 실계정 또는 Telegram 서버 기능 검증이 끝난 것은 아닙니다.
