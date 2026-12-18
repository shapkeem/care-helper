namespace CareHelper.Mcp;

/// <summary>도구 결과: state = done(끝) / running(아직, job_id 로 이어 보기) / question(답 필요) / refused(시작 못 함)</summary>
public sealed record JobResult(string State, string? JobId, string? Error, List<McpEvent> Events)
{
    public T? Last<T>(string name) where T : class =>
        Events.LastOrDefault(e => e.Name == name && e.Data is T)?.Data as T;

    public List<string> Logs => Events.Where(e => e.Data is string && (e.Name.EndsWith("_log") || e.Name == "k_status"))
                                      .Select(e => (string)e.Data!).ToList();

    public object View(object? data = null) => new
    {
        state = State, job_id = JobId, error = Error, data,
        question = Events.LastOrDefault(e => McpJobs.IsQuestion(e))?.Data,
        log = Logs,
    };
}

public sealed class McpJobs
{
    sealed record Job(string Feature, int Mark, Func<string, bool> Filter, Func<bool> Busy);

    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(50);
    readonly McpEvents _ev;
    readonly Dictionary<string, Job> _jobs = new();
    int _n;

    public McpJobs(McpEvents ev) => _ev = ev;

    public static bool IsQuestion(McpEvent e) =>
        (e.Name == "k_question" && e.Data != null) || e.Name == "conv_errors" || e.Name == "conv_review";

    public async Task<JobResult> RunAsync(string feature, Func<string, bool> filter, Func<bool> busy, Func<string?> start, TimeSpan? wait = null)
    {
        int mark = _ev.Mark;
        var err = start();
        if (err != null) return new JobResult("refused", null, err, new());
        var job = new Job(feature, mark, filter, busy);
        string id;
        lock (_jobs) _jobs[id = $"{feature}-{++_n}"] = job;
        return await WaitAsync(id, job, mark, wait ?? Wait);
    }

    /// <summary>job_status / 답한 뒤 이어서 기다리기. 이전에 돌려준 알림 다음부터.</summary>
    public async Task<JobResult> ContinueAsync(string jobId, TimeSpan? wait = null)
    {
        Job? job;
        lock (_jobs) _jobs.TryGetValue(jobId, out job);
        if (job == null) return new JobResult("refused", null, "그런 작업 번호가 없어요.", new());
        return await WaitAsync(jobId, job, _ev.Mark, wait ?? Wait, fromStart: job.Mark);
    }

    public string? FeatureOf(string jobId)
    {
        lock (_jobs) return _jobs.TryGetValue(jobId, out var j) ? j.Feature : null;
    }

    async Task<JobResult> WaitAsync(string id, Job job, int mark, TimeSpan wait, int? fromStart = null)
    {
        bool ended = await _ev.WaitAsync(mark, e => job.Filter(e.Name) && IsQuestion(e), () => !job.Busy(), wait);
        var events = _ev.Since(fromStart ?? job.Mark, job.Filter);
        var newer = _ev.Since(mark, job.Filter);
        if (newer.Any(IsQuestion) && job.Busy()) return new JobResult("question", id, null, events);
        if (!ended) return new JobResult("running", id, null, events);
        lock (_jobs) _jobs.Remove(id);
        return new JobResult("done", null, null, events);
    }
}
