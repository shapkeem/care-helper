# 맞돌도우미 MCP 설계 (C#판)

## 목표
맞돌도우미(C#판)의 모든 기능을 Claude가 MCP 도구로 쓸 수 있게 한다. 프로그램이 켜져 있을 때만 동작하고, 같은 크롬·로그인·설정을 그대로 쓴다.

## 정한 것 (직원 확인)
- 방식: 프로그램 **안에** MCP 서버를 둔다. 프로그램이 꺼져 있으면 연결되지 않는다.
- 저장·수정·삭제 확인: **채팅 표 + "진행"**. 프로그램은 미리보기에서 받은 확인번호와 확인 문구가 없으면 저장을 거절한다.
- 범위: 메뉴 9개 전부 + 설정·로그인·크롬·업데이트.
- 비밀번호·Jev 키·인증서 비밀번호는 도구 인자로 받지 않는다. 도구를 부르면 프로그램 화면에 입력 창이 뜨고 직원이 직접 친다.

## 구조
- `CareHelper.Core/Mcp/`
  - `McpServer.cs`: `HttpListener`로 `http://127.0.0.1:<포트>/mcp` 를 연다. MCP Streamable HTTP의 JSON 응답 방식만 쓴다 (`initialize`, `notifications/initialized`, `tools/list`, `tools/call`, `ping`). 외부 패키지 없이 System.Text.Json으로 처리.
  - 보안: 127.0.0.1만 연다. 요청 헤더 `Authorization: Bearer <토큰>` 이 맞아야 받는다. 토큰은 처음 켤 때 만들어 `%APPDATA%\맞춤돌봄도우미\mcp.json` (포트·토큰)에 저장.
  - `McpTools.cs`: 도구 목록과 각 도구 → `Api` 메서드 연결.
  - `McpJobs.cs`: `Api`의 emit 이벤트를 받아 작업별로 모은다. 오래 걸리는 작업은 도구가 끝날 때까지(최대 약 50초) 기다리고, 안 끝나면 `job_id`를 돌려준다. `job_status`로 이어서 본다.
  - `McpConfirm.cs`: 미리보기 도구가 만든 내용에 확인번호(짧은 무작위 문자열)를 붙여 기억한다. 저장 도구는 `confirm_id`(그 번호)와 `confirm`(직원이 확인한 내용 요약)이 둘 다 있고, 번호의 내용이 지금 요청과 같을 때만 실행한다. 번호는 한 번 쓰면 없어지고 30분 뒤 만료.
- `MainWindow`: 이미 만든 `Api` 인스턴스를 그대로 MCP에 넘긴다 (화면과 MCP가 같은 상태를 본다). emit을 화면과 MCP 둘 다에 전달.
- 화면 쪽 표시: MCP로 한 일은 화면 아래 기록창에 `[Claude] …` 로 남고, 저장은 `C:\맞춤돌봄도우미\스킬작업기록.log` 에도 남긴다.
- 같은 기능이 화면에서 돌고 있으면(`AnyBusy`/기능별 busy) 도구는 "지금 화면에서 쓰는 중"으로 거절.
- 등록: 설정 화면에 [Claude 연결] 버튼 → `claude mcp add --transport http care-helper http://127.0.0.1:<포트>/mcp --header "Authorization: Bearer <토큰>"` 를 실행(또는 복사)한다.

## 도구 목록
읽기(바로) / 저장(confirm 필요)로 나눈다. 이름은 영어 snake_case, 설명은 한국어.

공통
- `status` 읽기: goodeos·s-care 로그인 상태, 크롬, 버전, 바쁜 기능
- `job_status` 읽기, `answer_question` (작업 중 질문에 답), `stop_job`
- `open_chrome` / `close_chrome`, `auto_login` (저장된 계정으로 로그인)
- `update_app` 저장: 새 버전 받아 다시 켜기
- 설정: `get_settings` 읽기, `set_setting` 저장(아이디·숨김·인증서 이름·상담자 등 비밀 아닌 값), `ask_secret` (비밀번호/Jev 키/인증서 비밀번호 — 화면 입력 창을 띄우기만 함, 값은 도구 결과에 나오지 않음), `delete_login`

카톡 요청 처리
- `kakao_read` 읽기: 글 → 할 일 표 (+확인번호)
- `kakao_run` 저장: 확인번호의 표대로 등록·수정·삭제·실적·대직
- `kakao_refresh_lists` 읽기

제공계획서 변환
- `conv_info` 읽기, `conv_start` 읽기(변환·검사만, 사이트 저장 없음) → 오류·검토 목록
- `conv_fix_errors` / `conv_review` (오류 답·검토 답 넘기기; 파일만 바뀜)
- `conv_upload_preview` 읽기 (+확인번호), `conv_upload` 저장
- `conv_delete_output`, `conv_clear_leftovers` 저장(파일 삭제)

실적 확인 / 일일실적 점검
- `today_scan` 읽기 (+확인번호), `today_fill` 저장
- `daily_check` 읽기 (+확인번호), `daily_fill` 저장

장기부재 확인
- `absence_find`, `absence_load` 읽기 (+각 고칠 항목마다 확인번호)
- `absence_fix_reason`, `absence_fix_period`, `absence_delete_results`, `absence_insert_goodeos`, `absence_add_new`, `absence_fill_scare`, `absence_scare_resume` 저장

신규 매칭
- `match_run` 읽기, `match_get_exclude` 읽기, `match_set_exclude` 저장(설정만)

s-care
- `scare_plan_preview` 읽기 (+확인번호), `scare_plan_run` 저장
- `counsel_add_files` / `counsel_rows` / `counsel_remove` (파일 목록만), `counsel_preview` 읽기 (+확인번호), `counsel_run` 저장
- `docs_info`, `docs_load` 읽기, `docs_download` 저장(파일만)

## 중간 질문
`QuestionEv`가 오면 작업을 멈춘 채 도구 결과에 질문과 선택지를 돌려준다. Claude가 채팅으로 직원에게 묻고 `answer_question`으로 넘긴다.

## 오류 처리
- 프로그램이 꺼져 있으면 연결 실패 → Claude가 "맞돌도우미를 켜 주세요"라고 안내.
- 도구 안 예외는 도구 결과의 오류 문구로 돌려주고 프로그램은 계속 돈다.
- 백업 시간(0~4시)·로그인 필요는 기존 상태 문구를 그대로 돌려준다.

## 시험
- `CareHelper.Tests`: JSON-RPC 처리(initialize·tools/list·tools/call·잘못된 토큰), 확인번호 규칙(없음·다른 내용·재사용·만료 거절), 이벤트 → 작업 결과 모으기.
- 데모 모드(`--demo`)에서 MCP를 켜고 가짜 데이터로 도구를 하나씩 불러 본다. 실제 어르신 정보로 시험하지 않는다.

## 순서
1. 바탕: McpServer·토큰·확인번호·작업 모으기·status·설정 연결 버튼
2. 카톡 → 변환 → 실적 확인·일일점검 → 장기부재 → 매칭 → s-care 3개 → 설정·업데이트
3. 기능마다 시험 후 다음으로. 다 끝나면 4.10.0 배포 (배포 전 직원 확인).
