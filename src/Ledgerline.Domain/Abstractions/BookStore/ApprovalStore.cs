using Ledgerline.Domain.Approval;

namespace Ledgerline.Domain.Abstractions.BookStore;

// 账套库：审批规则、代理人、审批请求。

/// Storage port for approval rules, out-of-office delegates, and workflow requests.
public interface IApprovalStore
{
    // Rules
    IReadOnlyList<ApprovalRule> ListRules(int bookId);
    ApprovalRule? FindRuleById(int id);
    ApprovalRule AddRule(ApprovalRule rule);
    ApprovalRule UpdateRule(ApprovalRule rule);
    bool DeleteRule(int bookId, int id);

    // Delegates
    IReadOnlyList<ApprovalDelegate> ListDelegates(int bookId);
    ApprovalDelegate? FindDelegateById(int id);
    ApprovalDelegate AddDelegate(ApprovalDelegate approvalDelegate);
    bool DeleteDelegate(int bookId, int id);

    // Requests
    IReadOnlyList<ApprovalRequest> ListRequests(int bookId, ApprovalStatus? status = null);
    ApprovalRequest? FindRequestById(int id);
    ApprovalRequest? FindActiveRequest(int bookId, ApprovalDocType docType, string docNo);
    ApprovalRequest AddRequest(ApprovalRequest request);
    ApprovalRequest UpdateRequest(ApprovalRequest request);
}
