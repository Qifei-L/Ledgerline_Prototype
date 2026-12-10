using Ledgerline.Domain.Service;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: after-sales service (service items, loaners, service contracts, service orders).

/// Repository port for After-Sales Service Items, Loaners, Contracts, and Service Orders.
public interface IServiceManagementStore
{
    // Service Items
    IReadOnlyList<ServiceItem> ListServiceItems(int bookId, string? customerCode = null);
    ServiceItem? FindServiceItemById(int bookId, int id);
    ServiceItem? FindServiceItemByCode(int bookId, string code);
    bool ServiceItemCodeExists(int bookId, string code, int excludeId = 0);
    ServiceItem AddServiceItem(ServiceItem item);
    ServiceItem UpdateServiceItem(ServiceItem item);

    // Loaners
    IReadOnlyList<LoanerItem> ListLoaners(int bookId);
    LoanerItem? FindLoanerById(int bookId, int id);
    LoanerItem? FindLoanerByCode(int bookId, string code);
    bool LoanerCodeExists(int bookId, string code, int excludeId = 0);
    LoanerItem AddLoaner(LoanerItem loaner);
    LoanerItem UpdateLoaner(LoanerItem loaner);

    // Service Contracts
    IReadOnlyList<ServiceContract> ListContracts(int bookId, string? customerCode = null, ServiceContractStatus? status = null);
    ServiceContract? FindContractById(int bookId, int id);
    ServiceContract? FindContractByNo(int bookId, string no);
    ServiceContract AddContract(ServiceContract contract);
    ServiceContract UpdateContract(ServiceContract contract);

    // Service Orders
    IReadOnlyList<ServiceOrder> ListOrders(int bookId, string? customerCode = null, ServiceOrderStatus? status = null);
    ServiceOrder? FindOrderById(int bookId, int id);
    ServiceOrder? FindOrderByNo(int bookId, string no);
    ServiceOrder AddOrder(ServiceOrder order);
    ServiceOrder UpdateOrder(ServiceOrder order);
}
