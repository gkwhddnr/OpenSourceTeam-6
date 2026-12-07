using System;
using System.Threading;
using System.Threading.Tasks;
using EmployeeVoice;
using OpenSourceTeam6.UI.Core;

internal static class Checks
{
    private static int passed;

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + label);
        passed++;
    }

    private static EmployeeAiRequest Request(string utterance, EmployeeDecision decision = null)
    {
        var employee = new EmployeePersonality { traits = "조심스러움", stress = 35 };
        return new EmployeeAiRequest(Guid.NewGuid().ToString("D"), utterance, employee,
            StaffWorkRole.Restock, true, decision);
    }

    private static async Task ExpectRejected(Func<Task> operation, string label, string messageFragment)
    {
        try { await operation(); }
        catch (InvalidOperationException ex)
        {
            Check(ex.Message.Contains(messageFragment) && !ex.Message.Contains("PRIVATE"), label);
            return;
        }
        throw new InvalidOperationException("Expected rejection: " + label);
    }

    private static void CheckVisitReviews()
    {
        const string ramen = "Item_Ramen";
        const string snack = "Item_Snack";
        var reviews = new StoreVisitReviews();
        reviews.BeginDay(1);
        reviews.Enter(1);
        reviews.Acquired(1, ramen);
        reviews.Purchase(1, ramen, 6f);
        Check(reviews.Exit(1, ramen, false, VisitReply.None) && reviews.Average == 100d,
            "fast purchase and wanted stock score; unanswered category omitted");
        Check(!reviews.Exit(1, ramen, false, VisitReply.TimedOut), "duplicate exit is ignored");
        reviews.Enter(2);
        Check(reviews.Exit(2, ramen, true, VisitReply.Unavailable) && reviews.Average == 70d,
            "verified shortage plus truthful assistance scores 40");
        reviews.Enter(3);
        Check(reviews.Exit(3, null, false, VisitReply.TimedOut), "unanswered request scores zero");
        reviews.Enter(4);
        Check(!reviews.Exit(4, null, false, VisitReply.None), "unrated visit is omitted");
        reviews.Enter(5);
        reviews.Discard(5);
        Check(!reviews.Exit(5, ramen, true, VisitReply.TimedOut), "removed visitor is omitted");
        reviews.CloseDay();
        Check(reviews.ReviewCount == 3 && Math.Abs(reviews.Reputation - 63d) < 0.001d,
            "three valid visits update reputation");
        reviews.CloseDay();
        Check(Math.Abs(reviews.Reputation - 63d) < 0.001d, "closing is idempotent");
        reviews.BeginDay(2);
        reviews.Enter(6);
        reviews.Purchase(6, snack, null);
        Check(reviews.Exit(6, ramen, false, VisitReply.None) && reviews.Average == 60d,
            "confirmed purchase of a substitute");
        reviews.CloseDay();
        Check(Math.Abs(reviews.Reputation - 63d) < 0.001d, "fewer than three visits preserves reputation");
        Check(StoreVisitReviews.CheckoutScore(6f) == 100d && StoreVisitReviews.CheckoutScore(13f) == 60d &&
            StoreVisitReviews.CheckoutScore(20f) == 20d, "checkout time boundaries");

        reviews.BeginDay(1);
        for (int id = 1; id <= 3; id++)
        {
            reviews.Enter(id);
            reviews.Exit(id, null, false, VisitReply.TimedOut);
        }
        reviews.CloseDay();
        reviews.BeginDay(2);
        Check(reviews.ArrivalIntervalFactor == 1.25f && reviews.ReviewCount == 0, "low rating slows the next day");
        reviews.BeginDay(1);
        Check(reviews.Reputation == 70d && reviews.ArrivalIntervalFactor == 1f, "retry resets reputation");
        for (int day = 1; day <= 2; day++)
        {
            if (day > 1) reviews.BeginDay(day);
            for (int id = 1; id <= 3; id++)
            {
                reviews.Enter(id);
                reviews.Purchase(id, ramen, 5f);
                reviews.Exit(id, ramen, false, VisitReply.None);
            }
            reviews.CloseDay();
        }
        Check(reviews.ArrivalIntervalFactor == 0.8f, "high reputation speeds the next day");

        reviews.BeginDay(1);
        reviews.Enter(1, StoreVisitReviews.DirtScore(2, 1, 1, 1f));
        reviews.Acquired(1, ramen);
        Check(reviews.Exit(1, ramen, false, VisitReply.None, StoreVisitReviews.DirtScore(1, 0, 0, 0f)) &&
            Math.Abs(reviews.Average - 250d / 3d) < 0.001d && reviews.MainIssue == "매장 청결",
            "cleanliness uses both ends of the visit");
        reviews.Enter(2, 100f);
        Check(!reviews.Exit(2, null, false, VisitReply.None, 100f), "cleanliness alone does not rate a passerby-style visit");
        Check(StoreVisitReviews.DirtScore(4, 4, 4, 1f) == 100f, "dirt score is capped");
        Check(StoreVisitReviews.IsStockingMistake(0, 0, .029) &&
            !StoreVisitReviews.IsStockingMistake(0, 0, .03) &&
            StoreVisitReviews.IsStockingMistake(100, 100, .119) &&
            !StoreVisitReviews.IsStockingMistake(100, 100, .12), "stocking mistake probability bounds");

        var ledger = new StoreInventoryLedger(new[] { new StoreItemRecord("test-ramen", "라면", StoreItemCategory.Ramen, 1000, 2) });
        Check(ledger.TryPickupFromShelfByTag(ramen, 0, out _), "existing reservation for damage test");
        Check(ledger.TryDamageOne("test-ramen", out var damaged) &&
            damaged.CurrentStock == 0 && damaged.ReservedOnFloorCount == 1 &&
            ledger.TodayRevenueWon == 0 && ledger.TodayUnitsSold == 0, "damage changes shelf stock only");
        Check(!ledger.TryDamageOne("test-ramen", out _), "zero shelf stock is never damaged");
        Check(ledger.CommitPickedItemCheckout("test-ramen", 1, 1, "STAFF", "09:00", out _, out var revenue) &&
            revenue == 1000 && ledger.TodayUnitsSold == 1, "reserved unit can still be checked out after damage");
    }

    public static async Task Main(string[] args)
    {
        CheckVisitReviews();
        const string render = GatewayEmployeeAiService.DefaultBaseUrl;
        Check(GatewayEmployeeAiService.ResolveBaseUri("http://127.0.0.1:5127/") == new Uri(render),
            "legacy scene default resolves to the live Render service");
        Check(GatewayEmployeeAiService.ResolveBaseUri(null) == new Uri(render),
            "unset scene address resolves to the live Render service");
        Check(GatewayEmployeeAiService.ResolveBaseUri("http://localhost:5127") == new Uri("http://localhost:5127/"),
            "an explicit local development address remains local");
        string demoToken = new string('A', 64);
        Check(GatewayEmployeeAiService.ResolveDemoToken(new Uri(render), demoToken) == demoToken,
            "exact Render origin has a demo token");
        Check(GatewayEmployeeAiService.ResolveDemoToken(new Uri("http://127.0.0.1:5127"), demoToken) == null &&
            GatewayEmployeeAiService.ResolveDemoToken(new Uri("https://other.example"), demoToken) == null,
            "loopback and other providers never receive the Render token");
        foreach (var (destination, key) in new[]
        {
            ("https://different.onrender.com", demoToken),
            (render, "bad-token"),
            (render + ":8443", demoToken),
            (render + "/another-path", demoToken)
        })
        {
            bool rejected = false;
            try { GatewayEmployeeAiService.ResolveDemoToken(new Uri(destination), key); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "unsafe Render destination or token is rejected");
        }
        var service = new GatewayEmployeeAiService(args[0]);
        var token = CancellationToken.None;
        var proposal = await service.ClassifyAsync(Request("병신아 라면 채워"), token);
        Check(proposal.Intent == "RESTOCK" && proposal.Target == "RAMEN" &&
            proposal.Tone == "INSULT" && proposal.Reaction == "ACCEPT_COMPLAIN", "classification mapping");
        var final = new EmployeeDecision("RESTOCK", "RAMEN", "INSULT", "REFUSE_EMOTION");
        Check(await service.DialogueAsync(Request("병신아 라면 채워", final), token) == "지금은 못 하겠어요.",
            "dialogue carries the chosen action");
        await ExpectRejected(() => service.ClassifyAsync(Request("다른 요청"), token), "correlation", "응답 형식");
        await ExpectRejected(() => service.ClassifyAsync(Request("잘못된 조합"), token), "invalid target", "응답 형식");
        await ExpectRejected(() => service.ClassifyAsync(Request("한도 확인"), token), "redacted 429", "요청 한도");
        await ExpectRejected(() => service.DialogueAsync(Request("빈 대사", final), token),
            "empty line rejected for fallback", "응답 형식");
        var stopped = new GatewayEmployeeAiService(args[1]);
        await ExpectRejected(() => stopped.ClassifyAsync(Request("연결 확인"), token), "server stopped", "연결할 수 없습니다");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            bool observed = false;
            try { await service.ClassifyAsync(Request("취소된 요청"), cancelled.Token); }
            catch (OperationCanceledException) { observed = true; }
            Check(observed, "cancellation");
        }
        using (var personaClient = new PersonaEvaluationClient(args[0]))
        {
            var persona = await personaClient.EvaluateAsync("김민수", "성실하지만 예민하다", token);
            Check(persona.HourlyWageWon == 16000 && persona.Diligence == 85 && persona.Laziness == 35 &&
                persona.Loyalty == 60 && Math.Abs(persona.WorkStressMultiplier - 1.25f) < 0.001f &&
                Math.Abs(persona.WorkFatigueMultiplier - 1.15f) < 0.001f && persona.SummaryReason.Contains("16,000"),
                "persona evaluation response");
            var originalProfile = EmployeePersonalityProfile.CreatePreset3Timid();
            var baseline = new EmployeePersonaSetupData("김민수", "성실하지만 예민하다", 10030, originalProfile);
            var prepared = persona.BuildPersona(baseline);
            Check(prepared.HourlyWageWon == 16000 && prepared.Profile.Archetype == originalProfile.Archetype &&
                prepared.Profile.Diligence == 85 && prepared.Profile.Laziness == 35 && prepared.Profile.Loyalty == 60 &&
                Math.Abs(prepared.Profile.WorkStressMultiplier - 1.25f) < 0.001f &&
                Math.Abs(prepared.Profile.WageSensitivityMultiplier - 1.1f) < 0.001f &&
                prepared.Profile.RestRecoveryMultiplier == originalProfile.RestRecoveryMultiplier,
                "evaluated profile preserves non-evaluated fields");
            Check(Math.Abs(StressRules.EvaluateContinuousStressDelta(StaffWorkRole.Restock, false, prepared.Profile,
                EmotionStatRates.CreateDemoDefault(), 1f) - 1.5f) < 0.001f, "evaluated work stress multiplier");
            bool staleRejected = false;
            try { persona.BuildPersona(new EmployeePersonaSetupData("김민수", "수정된 성격")); }
            catch (InvalidOperationException) { staleRejected = true; }
            Check(staleRejected, "changed input rejects stale evaluation");
            foreach (string invalid in new[] { "버전 오류", "시급 오류", "배율 오류", "누락 오류", "요청 오류" })
                await ExpectRejected(() => personaClient.EvaluateAsync("김민수", invalid), "invalid persona " + invalid, "응답");
            await ExpectRejected(() => personaClient.EvaluateAsync(" ", "성실함"), "empty name", "이름");
            await ExpectRejected(() => personaClient.EvaluateAsync("김민수", new string('가', 51)), "long traits", "성격");
            var slow = personaClient.EvaluateAsync("김민수", "심사지연");
            Check(personaClient.IsPending, "pending evaluation");
            await ExpectRejected(() => personaClient.EvaluateAsync("김민수", "두 번째"), "duplicate submission", "이미");
            personaClient.Cancel();
            bool wasCancelled = false;
            try { await slow; } catch (OperationCanceledException) { wasCancelled = true; }
            Check(wasCancelled && !personaClient.IsPending, "persona cancellation and cleanup");
        }
        foreach (string rest in new[] { "휴식해", "좀 쉬어", "잠깐 쉬어", "그만하고 쉬어", "저기 가서 휴식", "저기 가서 쉬어", "민수야 쉬어" })
            Check(VoiceMovementIntegration.IsRestCommand(rest), "rest command " + rest);
        foreach (string notRest in new[] { "쉬지 마", "휴식하지 마", "쉬는 건 취소하지 마", "라면 채우고 쉬어", "쉬지 말고 계산해", "청소한 다음에 쉬어" })
            Check(!VoiceMovementIntegration.IsRestCommand(notRest), "unsafe rest command " + notRest);
        Check(!VoiceMovementIntegration.IsMixedCommand("그만하고 쉬어"), "affirmative rest is not mixed");
        Check(VoiceMovementIntegration.IsMixedCommand("라면 채우고 나서 쉬어") ||
              !VoiceMovementIntegration.IsRestCommand("라면 채우고 쉬어"), "work then rest is not immediate");
        var rates = EmotionStatRates.CreateDemoDefault();
        var profile = EmployeePersonalityProfile.CreatePreset1Diligent();
        Check(Math.Abs(VoiceMovementIntegration.EvaluateFatigueDelta(false, rates, profile, 1.25f, 1f) - 1f) < 0.001f,
            "work fatigue multiplier");
        Check(Math.Abs(VoiceMovementIntegration.EvaluateFatigueDelta(true, rates, profile, 1.25f, 1f) -
            VoiceMovementIntegration.EvaluateFatigueDelta(true, rates, profile, 1f, 1f)) < 0.001f,
            "work multiplier does not alter rest recovery");
        Check(VoiceMovementIntegration.IsCancelCommand("민수야 그만해"), "immediate cancellation");
        Check(!VoiceMovementIntegration.IsCancelCommand("취소하지마"), "negated cancellation");
        Check(VoiceMovementIntegration.IsMixedCommand("그만하고 라면 채워"), "mixed command");
        Check(VoiceMovementIntegration.HasNegation("계산하지마"), "negated work");
        Check(VoiceMovementIntegration.IsUnspecifiedRestockCommand("진열해줘", "민수"), "missing category");
        var employee = new EmployeePersonality { stress = 20, archetype = EmployeeArchetype.Standard };
        Check(VoiceMovementIntegration.SelectTeamReaction(employee, EmployeeAction.ACCEPT_COMPLAIN, 0.1)
            == EmployeeAction.ACCEPT_NORMAL, "proposal does not select final action");
        Check(VoiceMovementIntegration.SelectTeamReaction(employee, EmployeeAction.ACCEPT_COMPLAIN, 0.87)
            == EmployeeAction.ACCEPT_COMPLAIN, "proposal weight affects selection");
        Check(VoiceMovementIntegration.SelectTeamReaction(employee, EmployeeAction.ACCEPT_NORMAL, 0.87)
            == EmployeeAction.ACCEPT_NORMAL, "same sample with different proposal");
        bool mistakeSelected = false;
        foreach (EmployeeArchetype archetype in Enum.GetValues(typeof(EmployeeArchetype)))
        foreach (var stress in new[] { 0, 39, 40, 69, 70, 89, 90, 100 })
        {
            employee.archetype = archetype;
            employee.stress = stress;
            for (int sample = 0; sample < 100; sample++)
                mistakeSelected |= VoiceMovementIntegration.SelectTeamReaction(employee,
                    EmployeeAction.ACCEPT_NORMAL, sample / 100.0) == EmployeeAction.MISTAKE;
        }
        Check(!mistakeSelected, "disabled mistake across archetypes and stress bands");
        Console.WriteLine("Unity managed checks passed: " + passed);
    }
}
