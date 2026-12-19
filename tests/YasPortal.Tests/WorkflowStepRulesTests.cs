using Xunit;
using YasPortal.Domain.Workflows;

namespace YasPortal.Tests;

// Step rules tests: the checks the workflow editor makes before saving a step (parallel groups, form parts,
// level limits, the reject policy default when "one is enough" is chosen) and the preview warning for a requester who approves themselves.
public class WorkflowStepRulesTests
{
    private static WorkflowStepDefinition Fixed(WorkflowTypeCode type, int order, string name, Guid position) => new(type, order, name, position);

    [Fact]
    public void An_escalation_cannot_join_a_group_and_nothing_clashes_when_alone()
    {
        var sibling = Fixed(WorkflowTypeCode.Leave, 1, "الف", Guid.NewGuid());

        Assert.Null(WorkflowStepRules.ParallelMemberProblem([], ApproverRuleKind.EscalateToTreeLevel, null));
        Assert.NotNull(WorkflowStepRules.ParallelMemberProblem([sibling], ApproverRuleKind.EscalateToTreeLevel, null));
    }

    [Fact]
    public void The_same_fixed_position_cannot_sit_twice_in_one_group()
    {
        var position = Guid.NewGuid();
        var sibling = Fixed(WorkflowTypeCode.Leave, 1, "الف", position);

        Assert.NotNull(WorkflowStepRules.ParallelMemberProblem([sibling], ApproverRuleKind.SpecificPosition, position));
        Assert.Null(WorkflowStepRules.ParallelMemberProblem([sibling], ApproverRuleKind.SpecificPosition, Guid.NewGuid()));
    }

    [Fact]
    public void A_form_part_is_refused_for_an_escalation_an_all_group_and_a_part_already_taken()
    {
        var taken = Fixed(WorkflowTypeCode.Helpdesk, 1, "الف", Guid.NewGuid());
        taken.SetFillsPart(2);

        Assert.Null(WorkflowStepRules.FillsPartProblem(0, ApproverRuleKind.EscalateToTreeLevel, ParallelApprovalMode.All, [taken]));
        Assert.NotNull(WorkflowStepRules.FillsPartProblem(2, ApproverRuleKind.EscalateToTreeLevel, null, []));
        Assert.NotNull(WorkflowStepRules.FillsPartProblem(2, ApproverRuleKind.SpecificPosition, ParallelApprovalMode.All, []));
        Assert.Null(WorkflowStepRules.FillsPartProblem(2, ApproverRuleKind.SpecificPosition, ParallelApprovalMode.Any, []));
        Assert.NotNull(WorkflowStepRules.FillsPartProblem(2, ApproverRuleKind.SpecificPosition, null, [taken]));
    }

    [Fact]
    public void Part_problems_report_an_unassigned_part_and_pass_a_single_approver()
    {
        var step = Fixed(WorkflowTypeCode.Helpdesk, 1, "پشتیبان", Guid.NewGuid());

        Assert.Single(WorkflowStepRules.PartProblems(WorkflowTypeCode.Helpdesk, [step]));

        step.SetFillsPart(2);
        Assert.Empty(WorkflowStepRules.PartProblems(WorkflowTypeCode.Helpdesk, [step]));
    }

    [Fact]
    public void Part_problems_refuse_an_all_group_and_a_group_where_only_some_members_carry_the_part()
    {
        var a = Fixed(WorkflowTypeCode.Helpdesk, 1, "الف", Guid.NewGuid());
        var b = Fixed(WorkflowTypeCode.Helpdesk, 1, "ب", Guid.NewGuid());
        a.SetFillsPart(2);

        // Only one member carries the part.
        Assert.Single(WorkflowStepRules.PartProblems(WorkflowTypeCode.Helpdesk, [a, b]));

        // Both carry it but all must approve.
        b.SetFillsPart(2);
        Assert.Single(WorkflowStepRules.PartProblems(WorkflowTypeCode.Helpdesk, [a, b]));

        // One is enough: fine.
        a.SetParallelPolicy(ParallelApprovalMode.Any, ParallelRejectPolicy.WaitForAll);
        b.SetParallelPolicy(ParallelApprovalMode.Any, ParallelRejectPolicy.WaitForAll);
        Assert.Empty(WorkflowStepRules.PartProblems(WorkflowTypeCode.Helpdesk, [a, b]));
    }

    [Fact]
    public void Part_problems_ignore_inactive_steps()
    {
        var step = Fixed(WorkflowTypeCode.Helpdesk, 1, "پشتیبان", Guid.NewGuid());
        step.SetFillsPart(2);
        step.Deactivate();

        Assert.Single(WorkflowStepRules.PartProblems(WorkflowTypeCode.Helpdesk, [step]));
    }

    [Fact]
    public void One_is_enough_can_still_reject_at_once_when_the_admin_chooses_it()
    {
        var step = Fixed(WorkflowTypeCode.Leave, 1, "الف", Guid.NewGuid());

        step.SetParallelPolicy(ParallelApprovalMode.Any, ParallelRejectPolicy.Immediate);

        Assert.Equal(ParallelRejectPolicy.Immediate, step.RejectPolicy);
    }

    [Fact]
    public void Changing_from_all_to_one_is_enough_switches_reject_at_once_to_wait_for_everyone()
    {
        Assert.Equal(ParallelRejectPolicy.WaitForAll, WorkflowStepRules.PolicyAfterModeChange(ParallelApprovalMode.All, ParallelApprovalMode.Any, ParallelRejectPolicy.Immediate));

        // Every other change keeps the policy as it is.
        Assert.Equal(ParallelRejectPolicy.Immediate, WorkflowStepRules.PolicyAfterModeChange(ParallelApprovalMode.Any, ParallelApprovalMode.Any, ParallelRejectPolicy.Immediate));
        Assert.Equal(ParallelRejectPolicy.Immediate, WorkflowStepRules.PolicyAfterModeChange(ParallelApprovalMode.Any, ParallelApprovalMode.All, ParallelRejectPolicy.Immediate));
        Assert.Equal(ParallelRejectPolicy.WaitForAll, WorkflowStepRules.PolicyAfterModeChange(ParallelApprovalMode.All, ParallelApprovalMode.All, ParallelRejectPolicy.WaitForAll));
    }

    [Fact]
    public void Switching_to_an_escalation_clears_the_form_part()
    {
        var step = Fixed(WorkflowTypeCode.Helpdesk, 1, "الف", Guid.NewGuid());
        step.SetFillsPart(2);

        step.UseTreeLevel(2);

        Assert.Null(step.FillsPart);
    }

    [Fact]
    public void Levels_above_the_limits_are_refused()
    {
        var step = Fixed(WorkflowTypeCode.Leave, 1, "الف", Guid.NewGuid());

        Assert.Throws<ArgumentOutOfRangeException>(() => step.UseManagerLevel(WorkflowStepDefinition.MaxManagerLevel + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => step.UseTreeLevel(WorkflowStepDefinition.MaxTreeLevel + 1));
        step.UseManagerLevel(WorkflowStepDefinition.MaxManagerLevel);
        Assert.Equal(WorkflowStepDefinition.MaxManagerLevel, step.ManagerLevel);
    }

    [Fact]
    public void The_preview_marks_an_approver_who_is_the_requester_and_still_succeeds()
    {
        var requester = Guid.NewGuid();
        var other = Guid.NewGuid();
        var steps = new[] { Fixed(WorkflowTypeCode.Leave, 1, "خودم", requester), Fixed(WorkflowTypeCode.Leave, 2, "دیگری", other) };
        var resolution = WorkflowStepResolver.Resolve(steps, requester, new Dictionary<Guid, Guid?>());

        var preview = WorkflowPathPreview.From(resolution, requester);

        Assert.True(preview.Success);
        Assert.True(preview.Stages[0].Approvers[0].IsRequester);
        Assert.False(preview.Stages[1].Approvers[0].IsRequester);
        Assert.False(WorkflowPathPreview.From(resolution).Stages[0].Approvers[0].IsRequester);
    }
}
