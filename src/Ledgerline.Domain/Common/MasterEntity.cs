namespace Ledgerline.Prototypes.GeneralLedger;

/// Every master record has an immutable system-generated primary key (Id)
/// distinct from the user-editable business Code, so renaming Code never breaks
/// historical ledger entries, documents, or posting setups.
public interface IMasterEntity
{
    int Id { get; set; }
    string Code { get; set; }
}
