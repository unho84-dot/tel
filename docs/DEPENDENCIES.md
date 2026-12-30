# 개발 의존성

2026-12-30에 공식 NuGet 및 .NET 다운로드 정보를 확인했습니다.

| 의존성 | 버전 | 용도 | 확인 |
|---|---:|---|---|
| .NET SDK / WPF | 10.0.405 | Windows x64 데스크톱 | 로컬 `.tools`에 설치, Debug/Release 빌드 통과 |
| Microsoft.Data.Sqlite | 10.0.16 | SQLite 저장 | NuGet에서 netstandard2.0 지원 및 MIT 라이선스 표시 |
| Microsoft.Extensions.Hosting | 10.0.16 | DI/앱 호스트 | NuGet에서 net10.0 호환, MIT 라이선스 표시 |
| Microsoft.Extensions.Hosting.Abstractions | 10.0.16 | BackgroundService | NuGet에서 net10.0 호환, MIT 라이선스 표시 |
| CommunityToolkit.Mvvm | 8.4.2 | ObservableObject/RelayCommand | NuGet에서 .NET 8 이상 호환, MIT 라이선스 표시 |
| Microsoft.Extensions.Logging.Abstractions | 10.0.16 | 테스트/worker 로깅 추상화 | App/Scheduler transitive 및 테스트 direct reference |
| xUnit | 2.9.3 | 자동 테스트 | 테스트 프로젝트 전용 |
| Microsoft.NET.Test.Sdk | 17.14.1 | 테스트 실행기 | 테스트 프로젝트 전용 |

WPF는 Windows 전용이며 App 프로젝트가 `net10.0-windows`, `win-x64`, `SelfContained=true`로 설정되어 있습니다. 빌드는 통과했으며, 마지막 restore에서는 vulnerability source 연결이 차단되어 NU1900 audit warning이 발생했습니다.

참고: [Microsoft .NET 10 다운로드](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), [Microsoft.Data.Sqlite 10.0.16](https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.16), [Microsoft.Extensions.Hosting 10.0.16](https://www.nuget.org/packages/Microsoft.Extensions.Hosting/10.0.16), [Hosting.Abstractions 10.0.16](https://www.nuget.org/packages/Microsoft.Extensions.Hosting.Abstractions/10.0.16), [CommunityToolkit.Mvvm 8.4.2](https://www.nuget.org/packages/CommunityToolkit.Mvvm/8.4.2).
