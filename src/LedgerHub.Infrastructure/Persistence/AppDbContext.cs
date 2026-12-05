using LedgerHub.Application;
using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Tenancy;
using LedgerHub.Domain.Integration;
using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Workforce;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workflow;
using LedgerHub.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<CostCentre> CostCentres => Set<CostCentre>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectAssignment> ProjectAssignments => Set<ProjectAssignment>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<FixedAsset> FixedAssets => Set<FixedAsset>();
    public DbSet<BudgetLine> BudgetLines => Set<BudgetLine>();
    public DbSet<RecurringJournal> RecurringJournals => Set<RecurringJournal>();
    public DbSet<RecurringJournalLine> RecurringJournalLines => Set<RecurringJournalLine>();
    public DbSet<ExpenseClaim> ExpenseClaims => Set<ExpenseClaim>();
    public DbSet<ExpenseClaimLine> ExpenseClaimLines => Set<ExpenseClaimLine>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<PlatformSetting> PlatformSettings => Set<PlatformSetting>();
    public DbSet<BillingInvoice> BillingInvoices => Set<BillingInvoice>();
    public DbSet<PaymentEvent> PaymentEvents => Set<PaymentEvent>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<TenantSetting> TenantSettings => Set<TenantSetting>();

    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<UnitConversion> UnitConversions => Set<UnitConversion>();
    public DbSet<TaxCode> TaxCodes => Set<TaxCode>();
    public DbSet<TaxRate> TaxRates => Set<TaxRate>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockMove> StockMoves => Set<StockMove>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockBatch> StockBatches => Set<StockBatch>();
    public DbSet<Stocktake> Stocktakes => Set<Stocktake>();
    public DbSet<StocktakeLine> StocktakeLines => Set<StocktakeLine>();
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<PartyContact> PartyContacts => Set<PartyContact>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<ApprovalChain> ApprovalChains => Set<ApprovalChain>();
    public DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<ApprovalAction> ApprovalActions => Set<ApprovalAction>();
    public DbSet<Delegation> Delegations => Set<Delegation>();
    public DbSet<SodRule> SodRules => Set<SodRule>();
    public DbSet<DocumentAction> DocumentActions => Set<DocumentAction>();
    public DbSet<Job> Jobs => Set<Job>();

    public DbSet<FiscalPeriod> FiscalPeriods => Set<FiscalPeriod>();
    public DbSet<Journal> Journals => Set<Journal>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<SalesInvoice> SalesInvoices => Set<SalesInvoice>();
    public DbSet<PosTicket> PosTickets => Set<PosTicket>();
    public DbSet<SalesInvoiceLine> SalesInvoiceLines => Set<SalesInvoiceLine>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptAllocation> ReceiptAllocations => Set<ReceiptAllocation>();
    public DbSet<SupplierBill> SupplierBills => Set<SupplierBill>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<BankStatementLine> BankStatementLines => Set<BankStatementLine>();

    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeAssignment> EmployeeAssignments => Set<EmployeeAssignment>();
    public DbSet<EmployeeAllowance> EmployeeAllowances => Set<EmployeeAllowance>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Punch> Punches => Set<Punch>();
    public DbSet<ManualAttendance> ManualAttendances => Set<ManualAttendance>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveLedgerEntry> LeaveLedger => Set<LeaveLedgerEntry>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollLine> PayrollLines => Set<PayrollLine>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanInstalment> LoanInstalments => Set<LoanInstalment>();
    public DbSet<IntegrationLink> IntegrationLinks => Set<IntegrationLink>();
    public DbSet<PairingCode> PairingCodes => Set<PairingCode>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();
    public DbSet<PayrollPosting> PayrollPostings => Set<PayrollPosting>();
    public DbSet<PurchaseRequest> PurchaseRequests => Set<PurchaseRequest>();
    public DbSet<PurchaseRequestLine> PurchaseRequestLines => Set<PurchaseRequestLine>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<PriceList> PriceLists => Set<PriceList>();
    public DbSet<PriceListLine> PriceListLines => Set<PriceListLine>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<QuoteLine> QuoteLines => Set<QuoteLine>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<DeliveryNote> DeliveryNotes => Set<DeliveryNote>();
    public DbSet<DeliveryLine> DeliveryLines => Set<DeliveryLine>();
    public DbSet<LedgerHub.Domain.Ledger.ReturnDocument> ReturnDocuments => Set<LedgerHub.Domain.Ledger.ReturnDocument>();
    public DbSet<LedgerHub.Domain.Ledger.ReturnLine> ReturnLines => Set<LedgerHub.Domain.Ledger.ReturnLine>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<LedgerHub.Domain.Channels.WhatsAppLink> WhatsAppLinks => Set<LedgerHub.Domain.Channels.WhatsAppLink>();
    public DbSet<LedgerHub.Domain.Channels.WhatsAppMessage> WhatsAppMessages => Set<LedgerHub.Domain.Channels.WhatsAppMessage>();
    public DbSet<LedgerHub.Domain.Channels.WhatsAppPendingAction> WhatsAppPendingActions => Set<LedgerHub.Domain.Channels.WhatsAppPendingAction>();
    public DbSet<LedgerHub.Domain.Notify.Notification> Notifications => Set<LedgerHub.Domain.Notify.Notification>();
    public DbSet<LedgerHub.Domain.Notify.NotificationPreference> NotificationPreferences => Set<LedgerHub.Domain.Notify.NotificationPreference>();
    public DbSet<LedgerHub.Domain.Notify.NotificationDelivery> NotificationDeliveries => Set<LedgerHub.Domain.Notify.NotificationDelivery>();
    public DbSet<LedgerHub.Domain.Reports.SavedReport> SavedReports => Set<LedgerHub.Domain.Reports.SavedReport>();
    public DbSet<LedgerHub.Domain.Reports.SavedReportRun> SavedReportRuns => Set<LedgerHub.Domain.Reports.SavedReportRun>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Tenant>(e =>
        {
            e.ToTable("tenants");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.ShortName).HasMaxLength(50).IsRequired();
            e.HasIndex(x => x.ShortName).IsUnique();
        });
        b.Entity<CostCentre>(e =>
        {
            e.ToTable("cost_centres");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.Property(x => x.NameAr).HasMaxLength(200).IsRequired();
            e.Property(x => x.NameEn).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });
        b.Entity<Project>(e =>
        {
            e.ToTable("projects");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });
        b.Entity<ProjectAssignment>(e =>
        {
            e.ToTable("project_assignments");
            e.HasKey(x => x.Id);
            e.Property(x => x.SharePct).HasPrecision(5, 2);
            e.HasIndex(x => new { x.TenantId, x.EmployeeId, x.ProjectId, x.FromDate }).IsUnique();
        });
        b.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.Property(x => x.UserName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Email).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.UserName }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });
        b.Entity<Role>(e =>
        {
            e.ToTable("roles");
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });
        b.Entity<RolePermission>(e =>
        {
            e.ToTable("role_permissions");
            e.Property(x => x.Permission).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.RoleId, x.Permission }).IsUnique();
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId);
        });
        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_entries");
            e.Property(x => x.Action).HasMaxLength(100).IsRequired();
            e.Property(x => x.Entity).HasMaxLength(100).IsRequired();
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.Property(x => x.After).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.AtUtc });
        });
        b.Entity<Plan>(e =>
        {
            e.ToTable("plans");
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
        });
        b.Entity<BillingInvoice>(e =>
        {
            e.ToTable("billing_invoices");
            e.HasKey(x => x.Id);
            e.Property(x => x.Reference).HasMaxLength(40).IsRequired();
            e.Property(x => x.PlanCode).HasMaxLength(30).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.Provider).HasMaxLength(30).IsRequired();
            e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Reference }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });
        b.Entity<PaymentEvent>(e =>
        {
            e.ToTable("payment_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Provider).HasMaxLength(30).IsRequired();
            e.Property(x => x.EventId).HasMaxLength(80).IsRequired();
            e.Property(x => x.Kind).HasMaxLength(40).IsRequired();
            e.Property(x => x.Reference).HasMaxLength(40).IsRequired();
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Provider, x.EventId }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });
        b.Entity<ImportBatch>(e =>
        {
            e.ToTable("import_batches");
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasMaxLength(30).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.CreatedUtc });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });
        b.Entity<PlatformSetting>(e =>
        {
            e.ToTable("platform_settings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(1000).IsRequired();
        });
        b.Entity<Account>(e =>
        {
            e.ToTable("accounts");
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });
        b.Entity<TenantSetting>(e =>
        {
            e.ToTable("tenant_settings");
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
        });
        b.Entity<Branch>(e => { e.ToTable("branches"); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); });
        b.Entity<Unit>(e => { e.ToTable("units"); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); });
        b.Entity<UnitConversion>(e => { e.ToTable("unit_conversions"); e.HasIndex(x => new { x.TenantId, x.FromUnitId, x.ToUnitId }).IsUnique(); e.Property(x => x.Factor).HasPrecision(18, 8); });
        b.Entity<TaxCode>(e => { e.ToTable("tax_codes"); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); });
        b.Entity<TaxRate>(e => { e.ToTable("tax_rates"); e.Property(x => x.Rate).HasPrecision(9, 6); e.HasIndex(x => new { x.TenantId, x.TaxCodeId, x.EffectiveFrom }).IsUnique(); });
        b.Entity<Item>(e => { e.ToTable("items"); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); });
        b.Entity<Warehouse>(e => { e.ToTable("warehouses"); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); });
        b.Entity<StockBalance>(e => { e.ToTable("stock_balances"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.AvgCost).HasPrecision(18, 6); e.HasIndex(x => new { x.TenantId, x.ItemId, x.WarehouseId }).IsUnique(); });
        b.Entity<StockMove>(e => { e.ToTable("stock_moves"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitCost).HasPrecision(18, 6); e.HasIndex(x => new { x.TenantId, x.ItemId, x.WarehouseId, x.Date }); });
        b.Entity<StockTransfer>(e => { e.ToTable("stock_transfers"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitCost).HasPrecision(18, 6); });
        b.Entity<Stocktake>(e => e.ToTable("stocktakes"));
        b.Entity<StocktakeLine>(e => { e.ToTable("stocktake_lines"); e.Property(x => x.SystemQty).HasPrecision(18, 4); e.Property(x => x.CountedQty).HasPrecision(18, 4); e.HasIndex(x => x.StocktakeId); });
        b.Entity<StockBatch>(e => { e.ToTable("stock_batches"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.HasIndex(x => new { x.TenantId, x.ItemId, x.WarehouseId, x.BatchNo }).IsUnique(); });
        b.Entity<Party>(e => { e.ToTable("parties"); e.Property(x => x.CreditLimit).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.Kind, x.Code }).IsUnique(); });
        b.Entity<PartyContact>(e => e.ToTable("party_contacts"));
        b.Entity<Currency>(e => { e.ToTable("currencies"); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); });
        b.Entity<ExchangeRate>(e => { e.ToTable("exchange_rates"); e.Property(x => x.Rate).HasPrecision(18, 8); e.HasIndex(x => new { x.TenantId, x.CurrencyCode, x.Date }).IsUnique(); });
        b.Entity<ApprovalChain>(e => { e.ToTable("approval_chains"); e.Property(x => x.MinAmount).HasPrecision(18, 2); e.Property(x => x.MaxAmount).HasPrecision(18, 2); });
        b.Entity<ApprovalStep>(e => e.ToTable("approval_steps"));
        b.Entity<ApprovalRequest>(e => { e.ToTable("approval_requests"); e.Property(x => x.Amount).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.DocType, x.DocId }); });
        b.Entity<ApprovalAction>(e => e.ToTable("approval_actions"));
        b.Entity<Delegation>(e => e.ToTable("delegations"));
        b.Entity<SodRule>(e => e.ToTable("sod_rules"));
        b.Entity<DocumentAction>(e => { e.ToTable("document_actions"); e.HasIndex(x => new { x.TenantId, x.DocType, x.DocId }); });
        b.Entity<Job>(e => { e.ToTable("jobs"); e.HasIndex(x => new { x.TenantId, x.Status, x.RunAfterUtc }); });
        b.Entity<FiscalPeriod>(e => { e.ToTable("fiscal_periods"); e.HasIndex(x => new { x.TenantId, x.Year, x.Month }).IsUnique(); });
        b.Entity<Journal>(e => { e.ToTable("journals"); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); e.HasIndex(x => x.ReversesJournalId); });
        b.Entity<JournalLine>(e => { e.ToTable("journal_lines"); e.Property(x => x.Debit).HasPrecision(18, 2); e.Property(x => x.Credit).HasPrecision(18, 2); e.HasIndex(x => x.JournalId); e.HasIndex(x => x.AccountId); });
        b.Entity<SalesInvoice>(e => { e.ToTable("sales_invoices"); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.Property(x => x.Total).HasPrecision(18, 2); e.Property(x => x.Rate).HasPrecision(18, 8); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); });
        b.Entity<SalesInvoiceLine>(e => { e.ToTable("sales_invoice_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitPrice).HasPrecision(18, 4); e.Property(x => x.DiscountPct).HasPrecision(9, 4); e.Property(x => x.TaxRate).HasPrecision(9, 6); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.TaxAmount).HasPrecision(18, 2); });
        b.Entity<Receipt>(e => { e.ToTable("receipts"); e.Property(x => x.Amount).HasPrecision(18, 2); });
        b.Entity<ReceiptAllocation>(e => { e.ToTable("receipt_allocations"); e.Property(x => x.Amount).HasPrecision(18, 2); });
        b.Entity<SupplierBill>(e => { e.ToTable("supplier_bills"); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Vat).HasPrecision(18, 2); e.Property(x => x.Withholding).HasPrecision(18, 2); e.Property(x => x.Payable).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.SupplierId, x.SupplierInvoiceNo }); });
        b.Entity<SupplierPayment>(e => { e.ToTable("supplier_payments"); e.Property(x => x.Amount).HasPrecision(18, 2); });
        b.Entity<PaymentAllocation>(e => { e.ToTable("payment_allocations"); e.Property(x => x.Amount).HasPrecision(18, 2); });
        b.Entity<BankAccount>(e => e.ToTable("bank_accounts"));
        b.Entity<BankStatementLine>(e => { e.ToTable("bank_statement_lines"); e.Property(x => x.Amount).HasPrecision(18, 2); });
        b.Entity<Employee>(e => { e.ToTable("employees"); e.Property(x => x.BasicSalary).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); e.HasIndex(x => new { x.TenantId, x.ExternalId }); e.HasIndex(x => new { x.TenantId, x.UserId }); });
        b.Entity<EmployeeAssignment>(e => e.ToTable("employee_assignments"));
        b.Entity<EmployeeAllowance>(e => { e.ToTable("employee_allowances"); e.Property(x => x.Amount).HasPrecision(18, 2); });
        b.Entity<Shift>(e => e.ToTable("shifts"));
        b.Entity<Punch>(e => { e.ToTable("punches"); e.HasIndex(x => new { x.TenantId, x.EmployeeId, x.AtUtc }).IsUnique(); });
        b.Entity<ManualAttendance>(e => e.ToTable("manual_attendances"));
        b.Entity<LeaveType>(e => { e.ToTable("leave_types"); e.Property(x => x.AnnualDays).HasPrecision(9, 2); e.Property(x => x.CarryOverMax).HasPrecision(9, 2); e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique(); });
        b.Entity<LeaveLedgerEntry>(e => { e.ToTable("leave_ledger"); e.Property(x => x.Days).HasPrecision(9, 2); });
        b.Entity<LeaveRequest>(e => { e.ToTable("leave_requests"); e.Property(x => x.Days).HasPrecision(9, 2); });
        b.Entity<PayrollRun>(e => { e.ToTable("payroll_runs"); e.Property(x => x.SettingsSnapshot).HasColumnType("jsonb"); e.HasIndex(x => new { x.TenantId, x.Year, x.Month }).IsUnique(); });
        b.Entity<PayrollLine>(e => { e.ToTable("payroll_lines"); e.Property(x => x.Basic).HasPrecision(18, 2); e.Property(x => x.Allowances).HasPrecision(18, 2); e.Property(x => x.Overtime).HasPrecision(18, 2); e.Property(x => x.Gross).HasPrecision(18, 2); e.Property(x => x.Insurance).HasPrecision(18, 2); e.Property(x => x.EmployerInsurance).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.Property(x => x.LoanDeduction).HasPrecision(18, 2); e.Property(x => x.Net).HasPrecision(18, 2); });
        b.Entity<Loan>(e => { e.ToTable("loans"); e.Property(x => x.Principal).HasPrecision(18, 2); });
        b.Entity<LoanInstalment>(e => { e.ToTable("loan_instalments"); e.Property(x => x.Amount).HasPrecision(18, 2); });
        b.Entity<IntegrationLink>(e => { e.ToTable("integration_links"); e.HasIndex(x => x.KeyId).IsUnique(); e.HasIndex(x => x.LinkedTenantId); });
        b.Entity<PairingCode>(e => { e.ToTable("pairing_codes"); e.HasIndex(x => x.CodeHash).IsUnique(); });
        b.Entity<PayrollPosting>(e => { e.ToTable("payroll_postings"); e.Property(x => x.NetPayable).HasPrecision(18, 2); e.Property(x => x.TotalDebit).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.RunId, x.CalcVersion }).IsUnique(); });
        b.Entity<PurchaseRequest>(e => { e.ToTable("purchase_requests"); e.Property(x => x.Total).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); });
        b.Entity<PurchaseRequestLine>(e => { e.ToTable("purchase_request_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitPrice).HasPrecision(18, 4); e.Property(x => x.TaxRate).HasPrecision(9, 6); e.HasIndex(x => new { x.TenantId, x.RequestId }); });
        b.Entity<PurchaseOrder>(e => { e.ToTable("purchase_orders"); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.Property(x => x.Total).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); });
        b.Entity<PurchaseOrderLine>(e => { e.ToTable("purchase_order_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitPrice).HasPrecision(18, 4); e.Property(x => x.TaxRate).HasPrecision(9, 6); e.Property(x => x.ReceivedQty).HasPrecision(18, 4); e.Property(x => x.BilledQty).HasPrecision(18, 4); e.HasIndex(x => new { x.TenantId, x.OrderId }); });
        b.Entity<GoodsReceipt>(e => { e.ToTable("goods_receipts"); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); });
        b.Entity<GoodsReceiptLine>(e => { e.ToTable("goods_receipt_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.HasIndex(x => new { x.TenantId, x.ReceiptId }); });
        b.Entity<PriceList>(e => { e.ToTable("price_lists"); e.HasIndex(x => new { x.TenantId, x.Name }); });
        b.Entity<PriceListLine>(e => { e.ToTable("price_list_lines"); e.Property(x => x.UnitPrice).HasPrecision(18, 4); e.HasIndex(x => new { x.TenantId, x.PriceListId, x.ItemId }).IsUnique(); });
        b.Entity<Quote>(e => { e.ToTable("quotes"); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.Property(x => x.Total).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); });
        b.Entity<QuoteLine>(e => { e.ToTable("quote_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitPrice).HasPrecision(18, 4); e.Property(x => x.DiscountPct).HasPrecision(9, 4); e.Property(x => x.TaxRate).HasPrecision(9, 6); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.QuoteId }); });
        b.Entity<SalesOrder>(e => { e.ToTable("sales_orders"); e.Property(x => x.DiscountPct).HasPrecision(9, 4); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.Property(x => x.Total).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); });
        b.Entity<SalesOrderLine>(e => { e.ToTable("sales_order_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitPrice).HasPrecision(18, 4); e.Property(x => x.DiscountPct).HasPrecision(9, 4); e.Property(x => x.TaxRate).HasPrecision(9, 6); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.Property(x => x.DeliveredQty).HasPrecision(18, 4); e.Property(x => x.InvoicedQty).HasPrecision(18, 4); e.HasIndex(x => new { x.TenantId, x.OrderId }); });
        b.Entity<DeliveryNote>(e => { e.ToTable("delivery_notes"); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); });
        b.Entity<DeliveryLine>(e => { e.ToTable("delivery_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.HasIndex(x => new { x.TenantId, x.DeliveryId }); });
        b.Entity<LedgerHub.Domain.Ledger.ReturnDocument>(e => { e.ToTable("return_documents"); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.Property(x => x.Total).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.Kind, x.DocumentId }); });
        b.Entity<LedgerHub.Domain.Ledger.ReturnLine>(e => { e.ToTable("return_lines"); e.Property(x => x.Quantity).HasPrecision(18, 4); e.Property(x => x.UnitPrice).HasPrecision(18, 6); e.Property(x => x.TaxRate).HasPrecision(9, 4); e.Property(x => x.Net).HasPrecision(18, 2); e.Property(x => x.Tax).HasPrecision(18, 2); e.HasIndex(x => new { x.TenantId, x.ReturnId }); });
        b.Entity<WebhookEvent>(e => { e.ToTable("webhook_events"); e.HasIndex(x => new { x.TenantId, x.EventId }).IsUnique(); });
        b.Entity<OutboxEvent>(e => e.ToTable("outbox_events"));
        b.Entity<LedgerHub.Domain.Channels.WhatsAppLink>(e => { e.ToTable("whatsapp_links"); e.Property(x => x.Number).HasMaxLength(30).IsRequired(); e.Property(x => x.CodeHash).HasMaxLength(80); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique(); e.HasIndex(x => new { x.TenantId, x.UserId }); });
        b.Entity<LedgerHub.Domain.Channels.WhatsAppMessage>(e => { e.ToTable("whatsapp_messages"); e.Property(x => x.Number).HasMaxLength(30); e.Property(x => x.Direction).HasMaxLength(5); e.HasIndex(x => new { x.TenantId, x.Number, x.AtUtc }); });
        b.Entity<LedgerHub.Domain.Channels.WhatsAppPendingAction>(e => { e.ToTable("whatsapp_pending_actions"); e.Property(x => x.Kind).HasMaxLength(10); e.HasIndex(x => new { x.TenantId, x.UserId }); });
        b.Entity<LedgerHub.Domain.Notify.Notification>(e => { e.ToTable("notifications"); e.Property(x => x.TemplateCode).HasMaxLength(60).IsRequired(); e.HasIndex(x => new { x.TenantId, x.UserId, x.CreatedUtc }); });
        b.Entity<LedgerHub.Domain.Notify.NotificationPreference>(e => { e.ToTable("notification_preferences"); e.Property(x => x.Language).HasMaxLength(5); e.Property(x => x.WhatsAppNumber).HasMaxLength(30); e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique(); });
        b.Entity<LedgerHub.Domain.Notify.NotificationDelivery>(e => { e.ToTable("notification_deliveries"); e.Property(x => x.Channel).HasMaxLength(20); e.Property(x => x.Status).HasMaxLength(20); e.HasIndex(x => new { x.TenantId, x.NotificationId }); });
    }
}
