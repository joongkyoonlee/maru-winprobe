# GitHub Windows 러너 실측 결과 (2026-11-28)

- 실행: [2차 실행 46090893297](https://github.com/joongkyoonlee/maru-winprobe/actions/runs/46090893297), 커밋 `605c738`
- 환경: Windows Server 2022 Datacenter (build 20348), Windows Server 2025 Datacenter (build 26100). 둘 다 관리자 권한(runneradmin), 세션 2, 화면 1024×768 1대
- 결과: **두 서버 모두 42개 중 42개 통과, 실패 0** (샌드박스 10, 데스크톱 8, node-pty Node 7, node-pty Electron 7, 임베딩 10)

## 1차 실행에서 고친 것 (Maru가 아니라 프로브 쪽 문제)

[1차 실행 46090635852](https://github.com/joongkyoonlee/maru-winprobe/actions/runs/46090635852)는 서버마다 35개 중 33개가 통과했고, Electron 시험은 건너뛰었습니다. 원인 셋은 모두 시험 프로그램 쪽이었습니다.

| 항목 | 1차 결과 | 원인 | 수정 |
|---|---|---|---|
| S7 능력 부여 시 접속 | FAIL (exit 23, http 200) | 접속은 성공(200)했지만, AppContainer 안에서는 `NUL` 장치에 쓸 수 없어 curl이 쓰기 오류를 냄 | 응답 본문을 컨테이너 전용 폴더에 저장 |
| S9 작업 개체 종료 | FAIL (생존 1~2개) | 작업 개체가 프로세스를 끝내는 과정은 비동기인데, 닫자마자 확인함 | 프로세스마다 최대 5초 기다린 뒤 확인하고 이름도 기록. 2차에서 cmd·cmd·conhost 3개 모두 종료 |
| Electron node-pty | 건너뜀 | npm 11(Node 24)이 설치 스크립트를 기본으로 막아 electron.exe 내려받기를 생략함 | `electron/install.js`를 직접 실행 |

Maru에 주는 시사점이 두 가지 있습니다.
- Maru 샌드박스가 명령의 출력을 `NUL`로 버리는 방식을 쓰면 AppContainer 안에서 실패합니다.
- Maru를 npm 11로 빌드한다면, 설치 스크립트 승인 없이는 electron이나 네이티브 모듈 내려받기가 조용히 생략될 수 있습니다.

## 항목별 근거 (Server 2022 기준, 2025도 같은 판정)

| ID | 결과 | 근거 |
|---|---|---|
| S1~S5 | PASS | 프로필 생성, `SANDBOX_OK` 수신, 사용자 폴더 쓰기·읽기 "Access is denied", 전용 폴더 쓰기 성공 |
| S6 | PASS | 샌드박스 밖 http 200, 안은 exit 28(2022)·6(2025), http 000 |
| S7 | PASS | internetClient 능력을 주면 exit 0, http 200 |
| S8 | PASS | 프로세스 수 1개로 제한하면 손자 프로세스 실행 안 됨 |
| S9 | PASS | 작업 안 cmd·cmd·conhost 3개, 닫은 뒤 5초 안에 생존 0개 |
| S10 | PASS | AppContainer가 아닌 SID를 넣으면 CreateProcess 실패(Win32 4250), 표식 파일 없음 |
| D0~D7 | PASS | 대화형 세션, 캡처 1024×768, 마우스 ±0픽셀, 창 전환 3회, 캡처 픽셀 R255 G0 B255, 클릭 2회, `Maru 마루 테스트 123!` 그대로 도착 |
| P1~P7 (Node 24, ABI 137) | PASS | ConPTY, IsOutputRedirected=False, 한글 2회, 종료코드 7, 132열 |
| P1~P7 (Electron 45.5.0, ABI 150) | PASS | node-pty 1.1.0을 재빌드 없이 로드 |
| E1 | PASS | model.onnx 130,099,079B, tokenizer.json 34,363,442B, Hugging Face LFS 해시와 2개 모두 일치 |
| E4 | PASS | 스시 점수 [0.3054, 0.2702, 0.2729, 0.4740], 모델 카드와 최대 차이 0.0031. 후지산 0.608(카드 0.609) |
| E5·E6 | PASS | 한국어 4문항 4/4, 256차원으로 줄여도 4/4 |
| E8 | PASS | 512 설정 시 512토큰, 2048 설정 시 2048토큰 처리 |
| E9 | 참고 | 302~807 문장/초(러너마다 다름) |
| E10 | PASS | 네트워크 없이 캐시에서 같은 해시로 다시 찾음 |

## 관찰 사항

- node-pty 1.1.0으로 PowerShell을 강제 종료(P7)하면 `conpty_console_list_agent.js`가 `AttachConsole failed` 오류를 stderr에 남깁니다(실행마다 2회). 종료 이벤트는 정상으로 왔고, 오류는 별도 보조 프로세스에서 나므로 시험은 통과했습니다. Maru 데몬 로그에 같은 오류가 보이면 이 현상입니다.
- 러너는 관리자 권한이고 실제 모니터·한글 입력기가 없습니다. 그래서 데스크톱 항목과 "일반 사용자 권한에서 샌드박스" 판정은 사용자 PC 결과로 확정합니다.

## 아직 남은 것

- 사용자 PC(일반 권한, 실제 모니터, 한글 입력기) 실행 결과
- Maru 실행 파일(`maru-sandbox.exe`, `maru-cu.exe`)로 같은 시나리오 재현. 지금 결과는 "Maru가 기대는 Windows 기능이 된다"까지입니다
