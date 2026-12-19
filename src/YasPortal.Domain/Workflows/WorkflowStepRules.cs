namespace YasPortal.Domain.Workflows;

// Step rules: the checks the workflow editor page makes before it saves a step definition (who may sit in a
// parallel group, who may fill a form part, which form parts are left without a step).
// They live here, not in the page, so they can be tested and so the page and the request submission agree.
// Each check returns the Persian message to show, or null when everything is fine.
public static class WorkflowStepRules
{
    /// <summary>
    /// The reject policy a stage gets when its approval mode changes. Moving from "all must approve" to
    /// "one is enough" switches a "reject at once" stage to "wait for everyone", because a rejection that
    /// closes the request before the others answer is surprising there; the admin can still choose it
    /// again on purpose ("the first answer decides"). In every other case the policy stays as it was.
    /// </summary>
    public static ParallelRejectPolicy PolicyAfterModeChange(ParallelApprovalMode oldMode, ParallelApprovalMode newMode, ParallelRejectPolicy current) =>
        oldMode == ParallelApprovalMode.All && newMode == ParallelApprovalMode.Any
            ? ParallelRejectPolicy.WaitForAll
            : current;

    /// <summary>
    /// Why <paramref name="kind"/> / <paramref name="positionId"/> cannot sit in a group with
    /// <paramref name="siblings"/>, or null when it can: an escalation expands into its own sequence,
    /// and two members on the same fixed position would make that position approve twice side by side.
    /// </summary>
    public static string? ParallelMemberProblem(IReadOnlyCollection<WorkflowStepDefinition> siblings, ApproverRuleKind kind, Guid? positionId)
    {
        // Nobody else in the stage: it is an ordinary step, so nothing can clash.
        if (siblings.Count == 0)
            return null;

        // An escalation (new or already there) cannot share a stage.
        if (kind == ApproverRuleKind.EscalateToTreeLevel || siblings.Any(x => x.ApproverRuleKind == ApproverRuleKind.EscalateToTreeLevel))
            return "مرحله‌ی «ارجاع پله‌به‌پله» نمی‌تواند در گروه موازی باشد.";

        // The same fixed position twice in one stage would have to approve twice.
        if (kind == ApproverRuleKind.SpecificPosition && positionId is Guid pid && siblings.Any(x => x.ApproverPositionId == pid))
            return "یک سمت نمی‌تواند دو بار در یک گروه موازی بیاید.";

        return null;
    }

    /// <summary>
    /// Why a step cannot fill the chosen form part, or null when it can (0 = no part).
    /// <paramref name="groupMode"/> is the approval mode of the parallel group the step ends up in (null when it
    /// is alone); <paramref name="otherStages"/> are the steps outside this step's own stage.
    /// </summary>
    public static string? FillsPartProblem(int part, ApproverRuleKind kind, ParallelApprovalMode? groupMode, IEnumerable<WorkflowStepDefinition> otherStages)
    {
        // No part chosen: nothing to check.
        if (part == 0)
            return null;

        // An escalation has several approvers, so it cannot own one part.
        if (kind == ApproverRuleKind.EscalateToTreeLevel)
            return "مرحله‌ی «ارجاع پله‌به‌پله» چند تاییدکننده دارد و نمی‌تواند یک بخش فرم را تکمیل کند.";

        // In a group, the part is only possible when the first approval finishes the stage.
        if (groupMode == ParallelApprovalMode.All)
            return "در گروه موازی، بخش فرم فقط وقتی قابل تکمیل است که شرط تکمیل مرحله «تایید یکی کافی است» باشد؛ هر عضوی که اول تایید کند آن را پر می‌کند. ابتدا شرط تکمیل مرحله را تغییر دهید.";

        // One part belongs to one stage only.
        if (otherStages.Any(x => x.IsActive && x.FillsPart == part))
            return "این بخش از فرم قبلاً به مرحله‌ی دیگری اختصاص داده شده است.";

        return null;
    }

    /// <summary>What is wrong with how the type's form parts are assigned to its active steps (empty when all is well).</summary>
    public static List<string> PartProblems(WorkflowTypeCode type, IReadOnlyCollection<WorkflowStepDefinition> steps)
    {
        var problems = new List<string>();
        foreach (var part in WorkflowFieldCatalog.GetParts(type).Where(p => p.Part > 1))
        {
            var assigned = steps.Where(x => x.IsActive && x.FillsPart == part.Part).ToList();

            // Nobody fills this part: new requests of this type cannot be submitted.
            if (assigned.Count == 0)
            {
                problems.Add($"بخش «{part.Title}» به هیچ مرحله‌ای اختصاص داده نشده است؛ تا آن زمان ثبت درخواست جدید از این نوع ممکن نیست.");
                continue;
            }

            // The part is spread over several stages.
            if (assigned.Select(x => x.Order).Distinct().Count() > 1)
            {
                problems.Add($"بخش «{part.Title}» به بیش از یک مرحله اختصاص داده شده است؛ هر بخش فقط به یک مرحله تعلق دارد.");
                continue;
            }

            // One stage: look at who else is in it.
            var stage = steps.Where(x => x.IsActive && x.Order == assigned[0].Order).ToList();
            if (stage.Any(x => x.ApproverRuleKind == ApproverRuleKind.EscalateToTreeLevel))
                problems.Add($"بخش «{part.Title}» به مرحله‌ی «ارجاع پله‌به‌پله» اختصاص دارد که نمی‌تواند آن را تکمیل کند.");
            else if (stage.Count > 1 && stage.Count != assigned.Count)
                problems.Add($"بخش «{part.Title}» باید برای همه‌ی تاییدکننده‌های گروه موازی یکسان تنظیم شود.");
            else if (stage.Count > 1 && stage[0].ApprovalMode != ParallelApprovalMode.Any)
                problems.Add($"بخش «{part.Title}» به یک گروه موازی اختصاص دارد؛ شرط تکمیل آن گروه باید «تایید یکی کافی است» باشد.");
        }
        return problems;
    }
}
