using System.Text.Json.Nodes;
using CareHelper.Browser;

namespace CareHelper.Mcp;

public interface IMcpUi
{
    /// <summary>화면에 비밀번호 입력 창을 띄우고 직원이 저장하면 true. kind: goodeos_pw · jev_key · scare_pw · scare_cert_pw</summary>
    Task<bool> AskSecretAsync(string kind);
    /// <summary>화면 아래 알림 (예: "[Claude] 카톡 요청 3건 처리")</summary>
    void Notice(string text);
}

public sealed partial class McpTools
{
    readonly Api _api;
    readonly McpConfirm _cf = new();
    readonly McpJobs _jobs;
    readonly IMcpUi _ui;
    readonly List<McpTool> _all = new();
    public IReadOnlyList<McpTool> All => _all;
    public static string LogPath = Path.Combine(AppInfo.RosterDir, "스킬작업기록.log");

    public McpTools(Api api, McpEvents ev, IMcpUi ui)
    {
        _api = api;
        _jobs = new McpJobs(ev);
        _ui = ui;
        AddCommon();
        AddKakao();
        AddToday();
        AddConv();
        AddAbsence();
        AddMatch();
        AddScare();
    }

    void Add(string name, string desc, JsonObject schema, Func<JsonObject, Task<object?>> run) =>
        _all.Add(new McpTool(name, desc, schema, run));

    static (string, string, string, bool) P(string n, string t, string d, bool req = true) => (n, t, d, req);
    static (string, string, string, bool) ConfirmId => P("confirm_id", "string", "미리보기 도구가 준 확인번호");
    static (string, string, string, bool) ConfirmText => P("confirm", "string", "직원이 '진행'이라고 확인한 내용 요약");

    static string S(JsonObject a, string k) => (string?)a[k] ?? "";
    static List<string> L(JsonObject a, string k) => a[k] is JsonArray arr ? arr.Select(x => (string?)x ?? "").ToList() : new();
    static List<int> Ints(JsonObject a, string k) => a[k] is JsonArray arr ? arr.Select(x => (int)x!).ToList() : new();
    Func<bool> Busy(string key) => () => _api.B[key].V;

    void WriteLog(string tool, string confirm, string summary)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\tmcp\t{tool}\t{confirm.Replace('\n', ' ')}\t{summary.Replace('\n', ' ')}\n");
        }
        catch
        {
        }
        _ui.Notice($"[Claude] {summary}");
    }

    /// <summary>확인번호를 꺼내고 작업기록에 남긴다. 문제가 있으면 Fail.</summary>
    (T? Payload, McpFail? Fail) Confirmed<T>(JsonObject a, string tool) where T : class
    {
        var (p, sum, err) = _cf.Take<T>(S(a, "confirm_id"), tool, S(a, "confirm"));
        if (err != null) return (null, new McpFail(err));
        WriteLog(tool, S(a, "confirm"), sum ?? tool);
        return (p, null);
    }

    void AddCommon()
    {
        Add("status", "맞돌도우미 상태: goodeos·s-care 로그인, 크롬, 버전, 진행 중인 기능", McpSchema.Of(), async _ =>
        {
            var st = await _api.StatusAsync();
            return new
            {
                version = AppInfo.AppVersion, goodeos = st?.Text ?? "확인 중", goodeos_kind = st?.Kind, scare = st?.Scare,
                busy = _api.B.Where(b => b.Value.V).Select(b => b.Key).ToList(),
            };
        });
        Add("job_status", "아직 안 끝난 작업(job_id)을 이어서 기다린다 (최대 50초)", McpSchema.Of(P("job_id", "string", "작업 번호")),
            async a => (await _jobs.ContinueAsync(S(a, "job_id"))).View());
        Add("answer_question", "작업 중 질문(question)에 답하고 이어서 기다린다. 카톡 처리의 질문용. value 가 빈 글이면 건너뜀",
            McpSchema.Of(P("job_id", "string", "작업 번호"), P("value", "string", "선택지 중 하나 (건너뛰려면 빈 글)", false)), async a =>
            {
                if (_jobs.FeatureOf(S(a, "job_id")) != "kakao") return new McpFail("카톡 처리 작업의 질문만 이 도구로 답해요.");
                var v = S(a, "value");
                _api.KakaoAnswer(v.Length > 0 ? v : null);
                return (await _jobs.ContinueAsync(S(a, "job_id"))).View();
            });
        Add("stop_job", "진행 중인 카톡 처리 또는 서류 받기를 멈춘다", McpSchema.Of(P("feature", "string", "kakao 또는 docs")), a =>
        {
            if (S(a, "feature") == "docs") _api.DocsStop(); else _api.KakaoStop();
            return Task.FromResult<object?>("멈추라고 했어요. 하던 단계만 마치고 멈춰요.");
        });
        Add("open_chrome", "자동화 크롬 창을 띄우고 저장된 계정으로 goodeos 에 로그인", McpSchema.Of(), async _ =>
            (await _jobs.RunAsync("chrome", n => n == "settings_msg", Busy("chrome"), _api.OpenChrome)).View());
        Add("auto_login", "goodeos 에 저장된 계정으로 로그인 (창 없이)", McpSchema.Of(), async _ =>
        {
            await using var pw = await GoodeosChrome.OpenSessionAsync();
            await GoodeosChrome.GetPageAsync(pw);
            GoodeosChrome.ScheduleClose();
            return (await _api.StatusAsync())?.Text;
        });
        Add("close_chrome", "도구가 띄운 크롬을 끈다", McpSchema.Of(), _ =>
        {
            _api.CloseChrome();
            return Task.FromResult<object?>("껐어요.");
        });
        Add("get_settings", "저장된 설정 (비밀번호는 저장 여부만)", McpSchema.Of(), _ =>
        {
            var i = _api.Init();
            var sc = _api.ScareLoginInfo();
            var (planner, other, group) = _api.ScareInfo();
            return Task.FromResult<object?>(new
            {
                goodeos_id = i.UserId, goodeos_pw_saved = i.HasPw, jev_key_saved = i.HasJev || i.JevEnv, hide_chrome = i.HideChrome,
                scare_id = sc.Id, scare_cert_name = sc.CertName, scare_login_saved = sc.Saved,
                scare_planner = planner, scare_other = other, scare_group = group, scare_counselor = _api.CounselorSaved(),
                match_exclude = _api.MatchExclude(),
            });
        });
        Add("set_setting", "비밀이 아닌 설정 바꾸기. key: goodeos_id · hide_chrome(true/false) · scare_id · scare_cert_name · scare_planner · scare_counselor",
            McpSchema.Of(P("key", "string", "설정 이름"), P("value", "string", "새 값")), a =>
            {
                var v = S(a, "value").Trim();
                var i = _api.Init();
                MsgEv r;
                switch (S(a, "key"))
                {
                    case "goodeos_id": r = _api.SaveSettings(v, null, null, i.HideChrome); break;
                    case "hide_chrome": r = _api.SaveSettings(i.UserId, null, null, v == "true"); break;
                    case "scare_id": r = _api.SaveScareLogin(v, null, _api.ScareLoginInfo().CertName, null); break;
                    case "scare_cert_name": r = _api.SaveScareLogin(_api.ScareLoginInfo().Id, null, v, null); break;
                    case "scare_planner": Settings.Save(("scare_planner", v)); r = new MsgEv(true, "저장했어요."); break;
                    case "scare_counselor": Settings.Save(("scare_counselor", v)); r = new MsgEv(true, "저장했어요."); break;
                    default: return Task.FromResult<object?>(new McpFail("그 설정은 바꿀 수 없어요."));
                }
                if (r.Ok) WriteLog("set_setting", "직원 요청", $"설정 {S(a, "key")} 변경");
                return Task.FromResult<object?>(r.Ok ? r.Msg : new McpFail(r.Msg));
            });
        Add("ask_secret", "화면에 비밀번호 입력 창을 띄운다 (값은 직원이 직접 친다). kind: goodeos_pw · jev_key · scare_pw · scare_cert_pw",
            McpSchema.Of(P("kind", "string", "무엇을 입력받을지")), async a =>
                await _ui.AskSecretAsync(S(a, "kind")) ? "직원이 입력하고 저장했어요." : "직원이 입력 창을 닫았어요 (저장 안 함).");
        Add("delete_login", "저장된 로그인 정보 지우기. which: goodeos 또는 scare", McpSchema.Of(P("which", "string", "goodeos 또는 scare"), ConfirmText), a =>
        {
            if (S(a, "confirm").Trim().Length == 0) return Task.FromResult<object?>(new McpFail("직원 확인(confirm)이 필요해요."));
            WriteLog("delete_login", S(a, "confirm"), $"{S(a, "which")} 로그인 정보 지움");
            return Task.FromResult<object?>(S(a, "which") == "scare" ? _api.DeleteScareLogin() : _api.DeleteLogin());
        });
        Add("update_app", "새 버전이 있으면 받아서 다시 켠다 (진행 중인 작업이 없어야 함)", McpSchema.Of(ConfirmText), a =>
        {
            if (S(a, "confirm").Trim().Length == 0) return Task.FromResult<object?>(new McpFail("직원 확인(confirm)이 필요해요."));
            var r = _api.DoUpdate();
            if (r == null) WriteLog("update_app", S(a, "confirm"), "업데이트 시작");
            return Task.FromResult<object?>(r ?? "업데이트를 시작했어요. 끝나면 프로그램이 다시 켜져요.");
        });
    }
}
