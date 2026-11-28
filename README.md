# Maru 미확인 항목 Windows 실측 키트

`Aside 1.0.1125.1 구성 분석.docx`의 "자체 구현 설계" 표에서 Windows에서 한 번도 실행하지 못한 Maru 부품 4개를 실측하기 위한 체크리스트, 프로그램, 실행 절차입니다.

| Maru 부품 | 문서의 현재 상태 | 이 키트가 확인하는 것 |
|---|---|---|
| 샌드박스 도우미 `maru-sandbox.exe` | 빌드 확인, 실행은 미확인 | AppContainer 격리와 작업 개체 제한이 실제로 걸리는가 (S1~S10) |
| 데스크톱 조작 `maru-cu.exe` | 빌드 확인, 실행은 미확인 | 마우스·키보드 주입, 창 전환, 화면 캡처가 실제 데스크톱에서 되는가 (D0~D7) |
| 터미널 세션 (node-pty) | 파이프 방식만 통과 | node-pty가 Node와 Electron 45에서 ConPTY로 뜨고 입출력되는가 (P1~P7) |
| 기억 엔진 (384차원 임베딩) | 낱말 일치만 통과 | 모델 내려받기·해시 기록, ONNX 추론, 공개 기준값 재현, 한국어 검색 (E1~E10) |

## 범위와 한계 (먼저 읽기)

- Maru의 소스 코드와 실행 파일은 프로젝트 파일, 연결된 GitHub 저장소 어디에도 없습니다(2026-11-28 확인). 그래서 이 키트는 **Maru 실행 파일 자체가 아니라, Maru가 기대는 Windows 기능이 그 PC에서 동작하는지**를 독립 프로그램으로 확인합니다.
- 이 키트가 모두 통과해도 "Maru가 동작한다"는 뜻은 아닙니다. "Maru 설계가 기대는 기반이 그 PC에서 된다"는 뜻입니다. Maru 실행 파일이 생기면 `-MaruDir`로 부품 위치·해시·서명을 기록하고, 같은 시나리오를 Maru 명령으로 다시 돌려야 문서의 "실행은 미확인"을 지울 수 있습니다.
- 프로그램은 다른 앱을 건드리지 않습니다. 데스크톱 시험은 자기가 띄운 시험용 창 2개에만 입력하고, 샌드박스 시험은 `%USERPROFILE%\maru-probe-deny` 폴더를 만들었다가 지웁니다.

## 클라우드에서 이미 확인한 것 (Linux, 2026-11-28)

결과 파일: `results-cloud-linux/`

| 항목 | 결과 | 근거 |
|---|---|---|
| node-pty 1.1.0 + Node 22 | 7/7 통과 | `pty-node.json` |
| node-pty 1.1.0 + Electron 45.5.0 (재빌드 없이) | 7/7 통과 | `pty-electron.json`. 1.1.0은 N-API 방식이라 Electron ABI(150)에 그대로 붙습니다 |
| node-pty 1.0.0 + Electron 45.5.0 | 로드 실패 | `pty-electron-pty100.json`. `ERR_DLOPEN_FAILED`, ABI 127로 빌드된 모듈을 ABI 150이 거부. Electron용 재빌드(`electron-rebuild`)는 클라우드에서 Electron 헤더 서버 접속이 막혀 시험하지 못했습니다 |
| 임베딩 모델 실재 | 확인 | Hugging Face `hotchpotch/bekko-embedding-v1-a8m`: MIT, 384차원, ModernBERT 4층, 평균 풀링, 최대 8192토큰, `onnx/model.onnx` 130,099,079바이트 |
| 임베딩 프로브 로직 | 모의 모델로 동작 확인 | `embed-mock-plumbing.json`. 무작위 가중치 모델이라 E4·E5 실패가 정상이며, 기준값 비교가 실제로 틀린 모델을 걸러낸다는 확인입니다 |
| 실제 모델 가중치 추론 | **클라우드에서 불가** | 이 클라우드 환경은 huggingface.co 다운로드가 막혀 있음 |
| 샌드박스·데스크톱 C# 코드 | 컴파일 확인(C# 5, Mono) | Windows API 호출 자체는 Windows에서만 실행 가능 |

시사점: Maru가 node-pty 1.0.x를 쓰고 있다면 Electron 45에서 "없으면 파이프 방식"으로 떨어질 가능성이 큽니다. 문서의 "파이프 방식만 통과"가 이 때문인지 Maru의 `package.json`에서 node-pty 버전을 확인할 필요가 있습니다.

## 체크리스트

판정 칸은 실행 결과 `summary.md`에서 옮겨 적습니다. "어디서"는 그 항목을 믿을 수 있게 확인할 수 있는 최소 환경입니다.

### 샌드박스 (S)

| ID | 확인 | 합격 기준 | 어디서 |
|---|---|---|---|
| S1 | AppContainer 프로필 생성 | SID 발급 | GitHub Windows 러너 가능 |
| S2 | 격리 안에서 명령 실행 | `cmd /c echo` 출력 수신, 종료코드 0 | 러너 가능 |
| S3 | 사용자 폴더 쓰기 차단 | 파일이 생기지 않음 | 러너 가능 |
| S4 | 사용자 파일 읽기 차단 | 비밀 문자열이 출력되지 않음 | 러너 가능 |
| S5 | 컨테이너 전용 폴더 쓰기 허용 | 파일 생성됨 | 러너 가능 |
| S6 | 네트워크 차단 | 샌드박스 밖은 접속 성공, 안은 실패 | 러너 가능 |
| S7 | internetClient 능력 부여 시 접속 | 접속 성공 | 러너 가능 |
| S8 | 작업 개체 프로세스 수 제한 | 손자 프로세스 생성 실패 | 러너 가능 |
| S9 | 작업 개체 닫으면 하위 전부 종료 | 자식·손자 생존 0개 | 러너 가능 |
| S10 | 준비 실패 시 명령 미실행 | 잘못된 SID에서 프로세스 미생성, 표식 파일 없음 | 러너 가능 |

사용자 PC에서도 돌려야 하는 이유: 백신·EDR, 회사 보안 정책, 일반 사용자 권한(러너는 관리자 권한)에서 결과가 달라질 수 있습니다.

### 데스크톱 조작 (D)

| ID | 확인 | 합격 기준 | 어디서 |
|---|---|---|---|
| D0 | 대화형 데스크톱 세션 | 세션 0이 아니고 입력 데스크톱 열림 | 러너는 결과를 봐야 앎 |
| D1 | 화면 캡처 | PNG 저장, 단색 화면 아님 | 사용자 PC 필수 |
| D2 | 마우스 절대 좌표 이동 | 3점 모두 ±1픽셀 | 사용자 PC 필수 (DPI·다중 모니터) |
| D3 | 창 목록에서 대상 창 찾기 | 시험용 창 A·B 핸들 획득 | 러너 가능 |
| D4 | 창 전환 A→B→A | 3회 모두 전면 창 일치 | 사용자 PC 필수 (전면 창 잠금 정책) |
| D5 | 캡처 픽셀이 실제 화면과 일치 | A 창 배경 = 자홍색(±12) | 사용자 PC 필수 |
| D6 | 마우스 클릭 전달 | 버튼 클릭 수 = 2 | 사용자 PC 필수 |
| D7 | 키보드 입력(한글 포함) | `Maru 마루 테스트 123!` 그대로 도착 | 사용자 PC 필수 (한글 입력기 상태) |

데스크톱 항목은 실제 모니터 배율, 다중 모니터, 한글 입력기, 잠금 화면 여부에 따라 달라지므로 **사용자 Windows PC에서의 결과만 최종 판정**으로 씁니다. 러너 결과는 참고용입니다.

### 터미널 node-pty (P) — Node와 Electron 45 각각

| ID | 확인 | 합격 기준 |
|---|---|---|
| P1 | node-pty 로드 | 예외 없음 (Electron에서 ABI 불일치 없음) |
| P2 | 명령 실행·출력 수신 | `MARU_PTY_OK` 수신 |
| P3 | TTY로 인식 | Windows: `[Console]::IsOutputRedirected = False` |
| P4 | 한글 입력·출력 | 문자열이 입력 에코와 출력에 2회 이상 |
| P5 | 종료코드 전달 | `exit 7` → 7 |
| P6 | 창 크기 변경 반영 | 132열 |
| P7 | 강제 종료 | 10초 안에 종료 이벤트 |

러너 가능. 단 P4(한글)는 사용자 PC의 코드페이지(949)·PowerShell 버전에 따라 달라질 수 있어 사용자 PC 결과도 받습니다.

### 384차원 임베딩 (E)

| ID | 확인 | 합격 기준 |
|---|---|---|
| E1 | 내려받기·SHA-256 기록 | 파일 2개 받고, Hugging Face가 알려준 LFS 해시와 일치 |
| E2 | ONNX Runtime CPU 로드 | 세션 생성 |
| E3 | 출력 형태 | (1, 384), 유한값, L2 노름 1 |
| E4 | 모델 카드 기준값 재현 | 스시 예제 점수 최대 오차 ≤ 0.03, 후지산 1위·점수 0.609±0.03 |
| E5 | 한국어 기억 검색 | 4문항 중 3개 이상 1위 정답 |
| E6 | 256차원 절단 | 384차원 적중 수 이상 유지 |
| E7 | 결정성 | 같은 입력 반복 시 차이 < 1e-6 |
| E8 | 긴 입력 | 512 설정 시 512토큰 절단, 2048 설정 시 512 초과 처리 |
| E9 | 처리량 | 참고치 기록 |
| E10 | 오프라인 재사용 | 네트워크 없이 캐시에서 같은 해시로 다시 찾음 |

러너 가능. Maru가 bekko가 아닌 다른 384차원 모델을 쓰면 `embed_probe.py --model <저장소>`로 바꾸고, 이때 E4는 SKIP 됩니다.

## 실행 절차

### A. 사용자 Windows PC (최종 판정용)

준비물: Windows 10 1809 이상 또는 11, Node.js 24, Python 3.11 이상. C# 컴파일러는 Windows에 기본으로 들어 있는 .NET Framework 4.x의 `csc.exe`를 씁니다.

1. 이 폴더(`maru-winprobe`)를 PC로 복사합니다.
2. 관리자가 아닌 일반 PowerShell 창을 엽니다.
3. 다음을 실행합니다.
   ```powershell
   cd <복사한 경로>\maru-winprobe
   Set-ExecutionPolicy -Scope Process Bypass
   .\run-all.ps1
   ```
4. "데스크톱 조작" 단계가 시작되면 약 15초 동안 마우스·키보드를 만지지 않습니다. 자홍색·청록색 시험 창이 잠깐 뜨고 닫힙니다.
5. 끝나면 `results\<시각>\summary.md`와 `desktop-capture.png`가 생깁니다. 이 폴더를 그대로 공유하면 판정과 문서 갱신을 이어서 합니다.

일부만 다시 돌릴 때: `.\run-all.ps1 -Only desktop` 처럼 `sandbox`, `desktop`, `pty`, `embed` 중에서 고릅니다.

### B. GitHub Windows 클라우드 러너 (PC 없이)

1. 이 폴더를 비공개 GitHub 저장소의 루트로 올립니다(`.github/workflows/winprobe.yml` 포함).
2. Actions 탭에서 "Maru Windows probe"를 실행합니다. Windows Server 2022와 2025 두 대에서 동시에 돕니다.
3. 실행 요약 화면에 `summary.md`가 표시되고, 결과 폴더는 아티팩트로 내려받을 수 있습니다.

러너는 관리자 권한으로 돌고 실제 모니터가 없으므로 D 항목은 참고용입니다.

## 결과를 문서에 반영하는 기준

| 부품 | 키트 결과 | 문서 "확인 상태"에 쓸 표현 |
|---|---|---|
| 샌드박스 | S1~S10 모두 통과 (사용자 PC) | "Windows 기반 기능 실측 통과, Maru 실행 파일 실행은 미확인" |
| 데스크톱 조작 | D0~D7 모두 통과 (사용자 PC) | 같은 형식 |
| node-pty | P1~P7을 Electron에서 통과 | "Electron 45에서 node-pty(버전) 실측 통과" |
| 임베딩 | E1~E8, E10 통과 | "모델(이름·해시) 내려받기·추론·기준값 재현 통과" |

하나라도 실패하면 실패한 ID와 `detail` 값을 그대로 적고, 원인 확인 전에는 "통과"로 바꾸지 않습니다.

## 파일 구성

```
maru-winprobe/
  run-all.ps1                    한 번에 실행, summary.md 작성
  sandbox/SandboxProbe.cs        S1~S10
  desktop/DesktopProbe.cs        D0~D7 (자기 자신을 시험용 창으로 띄움)
  pty/pty_probe.js, package.json P1~P7 (node-pty 1.1.0, electron 45.5.0)
  embed/embed_probe.py           E1~E10
  .github/workflows/winprobe.yml GitHub Windows 러너 실행
  results-cloud-linux/           클라우드(Linux)에서 이미 낸 결과
  RESULTS-github-runner.md       GitHub Windows 러너(2022·2025) 실측 결과: 42/42 통과
  RESULTS-pc.md                  사용자 PC(Windows 11 Home) 실측 결과
```
