namespace CareHelper.Plan;

public static class PlanCodes
{
    public static readonly (string Code, string Name)[] ServiceCodeList =
    {
        ("11201", "방문-정보제공(사회.재난안전.보건.복지 정보제공)"), ("11301", "방문-생활안전점검(안전.위생관리.기타)"),
        ("11401", "방문-말벗(정서지원)"), ("11501", "방문-안전+안부+말벗"), ("11601", "방문-안전.안부+말벗+생활안전점검"),
        ("1A102", "방문-안전.안부+말벗+생활안전점검+정보제공"), ("11801", "방문-안전.안부+말벗+정보제공"),
        ("12101", "전화-안전.안부확인"), ("12201", "전화-정보제공(사회.재난안전.보건.복지 정보제공)"),
        ("12301", "전화-말벗(정서지원)"), ("12401", "전화-안전.안부+정보제공"), ("19101", "전화-안전.안부+정보제공+말벗"),
        ("12606", "전화-안전.안부+말벗"), ("13101", "ICT기기 사용방법교육"), ("13201", "ICT데이터 확인.점검"),
        ("14101", "ICT 관리.교육"), ("14102", "디지털 백신"), ("14201", "ICT 안전.안부확인"), ("21101", "문화여가활동"),
        ("21201", "평생교육활동"), ("21301", "체험여행활동"), ("21401", "여가활동"), ("21501", "문화활동"),
        ("22101", "자조모임"), ("31101", "영양교육"), ("33202", "보건교육"), ("33303", "건강교육"), ("31401", "영양+보건교육"),
        ("31501", "보건+건강교육"), ("31601", "영양+건강교육"), ("31701", "영양+보건+건강교육"), ("32101", "우울예방프로그램"),
        ("34202", "인지활동프로그램"), ("32301", "우울+인지프로그램"), ("41101", "외출동행"), ("43101", "식사관리"),
        ("43202", "청소관리"), ("42301", "식사+청소관리"), ("42401", "식사+청소+외출동행"), ("51101", "생활용품지원"),
        ("51201", "식료품지원"), ("51301", "후원금지원"), ("51401", "생활용품+식료품지원"), ("51501", "생활용품+식료품+후원금지원"),
        ("51601", "생활용품+기타서비스"), ("51701", "식료품지원+기타서비스"), ("51801", "생활용품+식료품+후원금지원+기타서비스"),
        ("52101", "주거위생개선지원"), ("52201", "주거환경개선지원"), ("52301", "주거위생+주거환경개선지원"),
        ("53101", "의료연계지원"), ("53201", "건강보조지원"), ("53301", "의료연계지원+건강보조지원"), ("54101", "기타서비스"),
        ("54201", "스마트빌리지"), ("55101", "영양교육+보건교육+건강교육"), ("55201", "우울예방+인지활동프로그램"),
        ("55301", "평생교육프로그램"), ("81101", "혹한기(겨울)"), ("81102", "혹서기(여름)"), ("81103", "기타"),
        ("91101", "광역실무협의체"), ("91102", "시군구실무협의체"), ("91103", "사례실무회의"), ("91104", "시군구심의판정위원회"),
        ("91201", "조회"), ("91202", "정기회의(월)"), ("91203", "정기회의(주)"), ("91204", "정기회의(기타)"), ("91205", "실무회의"),
        ("91206", "기타회의"), ("92101", "기초직무교육1"), ("92102", "기초직무교육2"), ("92103", "기초직무교육3"),
        ("92104", "역랑강화교육(중앙)"), ("92105", "역량강화교육(광역)"), ("92106", "심화교육"), ("92201", "법정의무교육"),
        ("92202", "기타교육"), ("93101", "선정조사,상담,제공계획"), ("93201", "기관업무지원"), ("93301", "지자체지원"),
        ("15101", "전화 안부확인"), ("15202", "방문 안부확인"), ("15303", "AI·디지털 안부확인"), ("16101", "생활안전점검·관리"),
        ("17101", "지지·격려·공감"), ("18101", "사회·재난대응 정보제공"), ("18202", "보건·복지 정보제공"),
        ("18303", "기타생활 정보제공"), ("18401", "사회·재난대응+보건·복지"), ("18501", "사회·재난대응+기타생활"),
        ("18601", "보건·복지+기타생활"), ("18701", "사회·재난대응+보건·복지+기타생활"), ("23101", "평생교육활동"),
        ("23202", "사회관계활동"), ("23303", "여가문화활동"), ("23404", "기타사회참여활동"), ("24101", "자조모임"),
        ("33101", "영양교육 프로그램"), ("33401", "영양+보건교육"), ("33501", "보건+건강교육"), ("33601", "영양+건강교육"),
        ("33701", "영양+보건+건강교육"), ("34101", "우울예방 프로그램"), ("34301", "우울+인지 프로그램"),
        ("43301", "식사+청소관리"), ("43401", "식사+청소+외출동행"), ("A1101", "개별상담·프로그램"),
        ("A1202", "집단상담·프로그램"), ("A1303", "치료지원"), ("B1101", "영양지원"), ("B1202", "가사지원"), ("B1303", "동행지원"),
        ("57101", "기타 서비스 연계"), ("92107", "기초교육"), ("92108", "기초+심화교육"), ("92109", "역량강화교육(지역)"),
        ("92110", "심리지원교육(중앙)"), ("92111", "심리지원교육(광역)"), ("92112", "심리지원교육(지역)"), ("92113", "직무교육"),
        ("C1101", "전화 안부확인"), ("C1202", "방문 안부확인"), ("C1303", "AI·디지털 안부확인"), ("C2101", "생활안전점검·관리"),
        ("C3101", "말벗(지지·격려·공감)"), ("C4101", "정보제공(사회·재난대응+보건·복지+기타생활)"),
        ("C5101", "전화안부+말벗+정보제공"), ("C6101", "방문안부+생활안전+말벗+정보제공"),
        ("C7101", "생활지원연계(생활용품+식료품+후원금+기타지원)"), ("C8101", "주거개선연계(주거위생+주거환경개선지원)"),
        ("C9101", "건강지원연계(의료연계+건강보조지원)"), ("CA101", "기타 서비스 연계"),
    };

    public static readonly Dictionary<string, string> ServiceCodes = ServiceCodeList.ToDictionary(x => x.Code, x => x.Name);

    /// <summary>프로그램에 들어 있는 코드 이름 (사용자가 바꾼 이름·새 코드를 빼면 이것으로 돌아간다)</summary>
    public static readonly Dictionary<string, string> BaseCodeNames = new(ServiceCodes);

    static PlanCodes()
    {
        try { ApplyCodeNames(LoadCodeNames()); } catch { }
    }

    /// <summary>[코드 수정]에서 적은 코드 이름 (새로 더한 코드 포함). settings.json 의 code_names</summary>
    public static Dictionary<string, string> LoadCodeNames()
    {
        var d = new Dictionary<string, string>();
        if (Settings.Load()["code_names"] is System.Text.Json.Nodes.JsonObject o)
            foreach (var (k, v) in o)
                if (v?.ToString() is string n && n.Trim().Length > 0)
                    d[PlanValues.CleanServiceCode(k)] = n.Trim();
        return d;
    }

    /// <summary>코드표 = 프로그램 기본 코드 + 사용자가 이름을 적은 코드 (같은 코드면 사용자 이름)</summary>
    public static void ApplyCodeNames(Dictionary<string, string> names)
    {
        ServiceCodes.Clear();
        foreach (var (k, v) in BaseCodeNames) ServiceCodes[k] = v;
        foreach (var (k, v) in names)
            if (k.Length > 0) ServiceCodes[k] = v;
        _codeMap = null;
    }

    /// <summary>코드 목록과 이름을 함께 저장한다. 이름은 프로그램 기본 이름과 다를 때만 남긴다.</summary>
    public static void SaveCodeMap(IEnumerable<(string Old, string New)> map, Dictionary<string, string> names)
    {
        var keep = new Dictionary<string, string>(LoadCodeNames());
        foreach (var (k, v) in names)
        {
            var c = PlanValues.CleanServiceCode(k);
            if (c.Length == 0) continue;
            if (v.Trim().Length == 0 || (BaseCodeNames.TryGetValue(c, out var b) && b == v.Trim())) keep.Remove(c);
            else keep[c] = v.Trim();
        }
        var o = new System.Text.Json.Nodes.JsonObject();
        foreach (var (k, v) in keep) o[k] = v;
        Settings.Save(("code_names", o));
        ApplyCodeNames(keep);
        SaveCodeMap(map);
    }

    /// <summary>옛 서비스코드 → 현재 서비스코드 기본값. 사용자가 [코드 수정]에서 고치면 settings.json 의 code_map 을 쓴다.</summary>
    public static readonly (string Old, string New)[] DefaultCodeMap =
    {
        ("11201", "1A102"), ("11301", "16101"), ("11401", "17101"), ("11501", "1A102"), ("11601", "1A102"), ("11801", "1A102"),
        ("12101", "15101"), ("12201", "19101"), ("12301", "19101"), ("12401", "19101"), ("12606", "19101"),
        ("13101", "15303"), ("13201", "15303"), ("14101", "15303"), ("14102", "15303"), ("14201", "15303"),
        ("21101", "23303"), ("21201", "23101"), ("21301", "23303"), ("21401", "23303"), ("21501", "23303"), ("22101", "24101"),
        ("31101", "33101"), ("31401", "33401"), ("31501", "33501"), ("31601", "33601"), ("31701", "33701"),
        ("32101", "34101"), ("32301", "34301"), ("42301", "43301"), ("42401", "43401"),
        ("54101", "57101"), ("55101", "33701"), ("55201", "34301"), ("55301", "23101"),
    };

    /// <summary>지금 쓰는 옛 코드 → 현재 코드 목록 (저장한 것이 있으면 그것, 없으면 기본값)</summary>
    public static List<(string Old, string New)> LoadCodeMap()
    {
        if (Settings.Load()["code_map"] is System.Text.Json.Nodes.JsonArray arr)
        {
            var list = new List<(string, string)>();
            foreach (var n in arr)
                if (n is System.Text.Json.Nodes.JsonArray p && p.Count == 2)
                    list.Add((p[0]?.ToString() ?? "", p[1]?.ToString() ?? ""));
            return list;
        }
        return DefaultCodeMap.ToList();
    }

    public static void SaveCodeMap(IEnumerable<(string Old, string New)> map)
    {
        var arr = new System.Text.Json.Nodes.JsonArray();
        foreach (var (o, n) in map)
            arr.Add(new System.Text.Json.Nodes.JsonArray(o, n));
        Settings.Save(("code_map", arr));
        _codeMap = null;
    }

    static Dictionary<string, string>? _codeMap;

    /// <summary>옛 코드면 현재 코드를, 아니면 null. 빈 줄·같은 값·코드표에 없는 현재 코드는 무시한다.</summary>
    public static string? MapOldCode(string cleaned)
    {
        var m = _codeMap ??= BuildCodeMap(LoadCodeMap());
        return m.TryGetValue(cleaned, out var n) ? n : null;
    }

    public static Dictionary<string, string> BuildCodeMap(IEnumerable<(string Old, string New)> map)
    {
        var d = new Dictionary<string, string>();
        foreach (var (o, n) in map)
        {
            var oc = PlanValues.CleanServiceCode(o);
            var nc = PlanValues.CleanServiceCode(n);
            if (oc.Length == 0 || nc.Length == 0 || oc == nc || !ServiceCodes.ContainsKey(nc)) continue;
            d[oc] = nc;
        }
        return d;
    }

    /// <summary>시험용: 목록을 직접 정한다 (null 이면 다음에 다시 읽음)</summary>
    public static void SetCodeMapForTest(IEnumerable<(string Old, string New)>? map) =>
        _codeMap = map == null ? null : BuildCodeMap(map);

    public static readonly HashSet<string> PhoneCodes = new() { "19101", "12101", "12201", "12301", "12401", "12606", "15101", "C1101", "C5101" };
    public const int MaxPhoneMinutes = 10; // 전화가 이보다 길면 시간을 잘못 쓴 것 같다고 묻는다 (실제로는 1~6분)
    public const int MinMinutes = 10; // 전화가 아닌 일정(방문 등)은 10분 이상
    public const string VisitCode = "1A102", OutingCode = "41101"; // 외출동행 바로 앞뒤의 같은 어르신 방문은 10분 미만도 둔다
    public static readonly Dictionary<string, string> EduCodes = new()
        { ["34202"] = "인지활동프로그램", ["33303"] = "건강교육", ["33101"] = "영양교육", ["33202"] = "보건교육" };
    public const int EduMinMinutes = 19;
    public static readonly Dictionary<string, string> GeneralGroupForbiddenCodes = new() { ["43202"] = "청소관리" };

    public static readonly string[] StandardHeaders =
    {
        "서비스일자", "계획 시작시간", "계획 종료시간", "실적 시작시간", "실적 종료시간",
        "대상자명", "대상자 생년월일", "대상자 성별",
        "생활지원사명", "생활지원사 생년월일", "생활지원사 성별",
        "서비스코드", "거래처코드(자원)",
    };
    public const int NumCols = 13;

    public const int ColDate = 0, ColStart = 1, ColEnd = 2, ColAStart = 3, ColAEnd = 4, ColName = 5, ColBirth = 6,
        ColGender = 7, ColWorker = 8, ColWorkerBirth = 9, ColWorkerGender = 10, ColCode = 11, ColVendor = 12;

    // 비어 있어도 자료 끝으로 보지 않는 칸: 실적 시간(원래 빈칸), 생년월일·성별(명단에서 채움), 거래처코드(기본값)
    public static readonly HashSet<int> EndCheckSkipCols = new()
        { ColAStart, ColAEnd, ColBirth, ColGender, ColWorkerBirth, ColWorkerGender, ColVendor };

    public static readonly Dictionary<int, string> FixFields = new()
        { [ColCode] = "서비스코드", [ColName] = "대상자", [ColDate] = "서비스일자", [ColEnd] = "종료시간", [ColWorker] = "생활지원사",
          [ColStart] = "계획시간" };
}
