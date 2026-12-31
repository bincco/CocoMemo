# CocoMemo

Windows용 메모 프로그램 `cocomemo`(.NET Framework 4.8)의 소스와 배포 저장소입니다.
이 저장소(`bincco/CocoMemo`) 하나에 소스 코드, 자동 빌드·서명 워크플로, Releases(실행 파일)가 모두 들어 있습니다.

`v*` 태그를 푸시하거나 Actions에서 워크플로를 실행하면 GitHub Actions(`.github/workflows/release.yml`)가 자동으로:

1. `Release` 구성(`net48`)으로 `cocomemo/cocomemo.csproj`를 빌드하고
2. `cocomemo/Update.cs`의 버전과 태그(`vX.Y.Z`)가 맞는지 확인한 뒤
3. 개인키(`SIGNING_KEY_XML`)로 `cocomemo.exe`에 RSA‑SHA256 서명(`cocomemo.exe.sig`)을 만들고
4. `cocomemo/Update.cs`에 들어 있는 공개키로 서명을 **다시 검증**한 다음
5. 이 저장소(`bincco/CocoMemo`)의 Releases에 `cocomemo.exe`와 `cocomemo.exe.sig`를 올립니다. (`.pdb`는 올리지 않습니다.)

릴리스 생성과 파일 업로드는 GitHub가 자동으로 제공하는 `GITHUB_TOKEN`(`permissions: contents: write`)으로 처리하므로, 따로 토큰(PAT)을 만들 필요가 없습니다.

## 처음 한 번: GitHub Secret 1개만 등록

저장소 → **Settings → Secrets and variables → Actions → New repository secret** 에 아래 **하나만** 추가하면 됩니다.
네이버 메일 등에 넣지 말고 GitHub 화면에서 직접 입력하세요.

| 이름 | 값 | 비고 |
| --- | --- | --- |
| `SIGNING_KEY_XML` | `문서\cocomemo-signing-key.xml` 파일 내용 전체 (한 줄 XML) | 개인키. 절대 커밋·공유 금지 |

> `SIGNING_KEY_XML`이 없으면 워크플로는 "Check required secret (SIGNING_KEY_XML)" 단계에서 무엇이 빠졌는지 알려 주고 즉시 멈춥니다. 아무것도 배포되지 않습니다.

## 새 버전 내는 법

1. `cocomemo/Update.cs` 맨 위의 두 줄을 올리고 커밋합니다.
   ```csharp
   [assembly: AssemblyVersion("1.5.1.0")]
   [assembly: AssemblyFileVersion("1.5.1.0")]
   ```
2. 태그를 만들어 푸시합니다. (태그의 앞 세 자리가 `FileVersion`의 `Major.Minor.Build`와 같아야 합니다.)
   ```bash
   git tag v1.5.1
   git push origin v1.5.1
   ```
   또는 GitHub → **Actions → Release CocoMemo → Run workflow** 에서 `tag`에 `v1.5.1`을 입력해 실행해도 됩니다.
   `tag`를 비워 두면 `cocomemo/Update.cs`의 `AssemblyFileVersion`에서 태그를 만듭니다. (예: `1.5.0.0` → `v1.5.0`)
3. 몇 분 뒤 `bincco/CocoMemo` Releases에 새 버전이 올라오고, 앱 사용자는 시작할 때 업데이트 알림을 받습니다.

## 규칙과 주의사항

- 태그 형식은 `vMAJOR.MINOR.PATCH` (예: `v1.5.1`)만 허용됩니다.
- 빌드된 `cocomemo.exe`의 `FileVersion`(앞 세 자리)이 태그와 다르면 워크플로가 실패합니다. 버전을 안 올리고 태그부터 만들지 마세요.
- 서명 후 `Update.cs`의 `PublicKey`로 검증이 실패하면 배포하지 않고 멈춥니다. (`SIGNING_KEY_XML`이 공개키와 짝이 맞지 않는 경우)
- 같은 태그로 다시 실행하면 기존 릴리스의 `cocomemo.exe`와 `cocomemo.exe.sig`를 덮어씁니다(`gh release upload --clobber`).
- 새 태그로 처음 만드는 릴리스는 `--latest`로 표시되어 앱의 자동 업데이트가 이 버전을 받습니다. 이미 있는 옛 릴리스(`v1.2.0`~`v1.5.0`)는 건드리지 않습니다.
- **보안 주의**: `cocomemo-signing-key.xml` 등 개인키 파일은 절대 이 저장소에 커밋하지 마세요. 개인키는 GitHub Actions Secret(`SIGNING_KEY_XML`)에만 둡니다. `.gitignore`가 `*-signing-key.xml`, `*.pem`, `*.key`, `*.pfx`, `*.sig`, `bin/`, `obj/` 등을 제외하지만, 커밋 전에 `git status`로 한 번 더 확인하세요. 개인키가 유출되면 새 키를 만들고 `Update.cs`의 `PublicKey`를 교체해야 합니다.
- 이 저장소는 **공개** 저장소이므로 소스 코드(C#)는 누구나 볼 수 있습니다. 비밀키와 서명 파일만 숨겨집니다.

## 로컬 빌드 (참고)

Visual Studio 2022(".NET 데스크톱 개발")로 `cocomemo.sln`을 열고 Release로 빌드하거나,

```bash
dotnet build cocomemo/cocomemo.csproj -c Release -f net48
```

기존의 `1_키만들기.bat` / `2_서명하기.bat` 로컬 서명 방식도 그대로 쓸 수 있지만, 자동 배포에서는 GitHub Actions가 서명까지 처리합니다.
