using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
    // The entity is called Vendor; the contract's Vendor schema is the response record.
    private static string? CreateSchemaReferenceId(JsonTypeInfo type)
    {
        if (type.Type == typeof(Vendors.VendorResponse))
        {
            return "Vendor";
        }

        if (type.Type == typeof(TaxRates.TaxRateResponse))
        {
            return "TaxRate";
        }

        if (type.Type == typeof(ProceedsAccounts.ProceedsAccountResponse))
        {
            return "ProceedsAccount";
        }

        if (type.Type == typeof(Categories.CategoryResponse))
        {
            return "Category";
        }

        if (type.Type == typeof(Articles.ArticleEanResponse))
        {
            return "ArticleEan";
        }

        if (type.Type == typeof(Articles.ArticleResponse))
        {
            return "Article";
        }

        if (type.Type == typeof(StockLocations.StockLocationResponse))
        {
            return "StockLocation";
        }

        if (type.Type == typeof(Registers.RegisterResponse))
        {
            return "Register";
        }

        if (type.Type == typeof(ProceedsAccounts.ProceedsAccountRef))
        {
            return "AccountRef";
        }

        if (type.Type == typeof(MovementReasons.MovementReasonResponse))
        {
            return "MovementReason";
        }

        if (type.Type == typeof(Stock.MovementResponse))
        {
            return "StockMovement";
        }

        if (type.Type == typeof(Stock.MovementLineResponse))
        {
            return "StockMovementLine";
        }

        if (type.Type == typeof(Inventory.InventoryRunResponse))
        {
            return "InventoryRun";
        }

        if (type.Type == typeof(Inventory.InventoryEntryResponse))
        {
            return "InventoryEntry";
        }

        if (type.Type == typeof(Inventory.InventoryArticleResponse))
        {
            return "InventoryArticle";
        }

        if (type.Type == typeof(Inventory.InventoryEntrySavedResponse))
        {
            return "InventoryEntrySaved";
        }

        if (type.Type == typeof(Inventory.InventoryEntryPageResponse))
        {
            return "InventoryEntryPage";
        }

        if (type.Type == typeof(Inventory.EvaluationRowResponse))
        {
            return "EvaluationRow";
        }

        if (type.Type == typeof(Inventory.EvaluationValuationResponse))
        {
            return "EvaluationValuation";
        }

        if (type.Type == typeof(Inventory.InventoryEvaluationResponse))
        {
            return "InventoryEvaluation";
        }

        if (type.Type == typeof(Inventory.BookingPreviewResponse))
        {
            return "BookingPreview";
        }

        if (type.Type == typeof(Inventory.RevaluationPreviewResponse))
        {
            return "RevaluationPreview";
        }

        // Point of sale (feature 010): the contract's names of the sale, tax and overview schemas.
        if (type.Type == typeof(Pos.SaleLineResponse))
        {
            return "SaleLine";
        }

        if (type.Type == typeof(Pos.TaxTotalResponse))
        {
            return "TaxTotal";
        }

        if (type.Type == typeof(Pos.RegisterTransactionSummary))
        {
            return "RegisterTransaction";
        }

        if (type.Type == typeof(Pos.DayFiguresResponse))
        {
            return "DayFigures";
        }

        if (type.Type == typeof(Pos.RegisterOverviewResponse))
        {
            return "RegisterOverview";
        }

        if (type.Type == typeof(Pos.DayClosingResponse))
        {
            return "DayClosing";
        }

        if (type.Type == typeof(Pos.DayClosingPageResponse))
        {
            return "DayClosingPage";
        }

        // The API names differ from the entity and helper types behind them.
        if (type.Type == typeof(History.HistoryEntryResponse))
        {
            return "HistoryEntry";
        }

        if (type.Type == typeof(CardTerminals.CardTerminalResponse))
        {
            return "CardTerminal";
        }

        if (type.Type == typeof(CardTerminals.CardTerminalDetailsResponse))
        {
            return "CardTerminalDetails";
        }

        if (type.Type == typeof(CardTerminals.CardTerminalSummaryResponse))
        {
            return "CardTerminalSummary";
        }

        if (type.Type == typeof(CardTerminals.MenuLockResponse))
        {
            return "MenuLock";
        }

        if (type.Type == typeof(CardTerminals.CardTerminalPinResponse))
        {
            return "CardTerminalPin";
        }

        if (type.Type == typeof(CardTerminals.CardTerminalInput))
        {
            return "CardTerminalInput";
        }

        if (type.Type == typeof(CardTerminals.CardTerminalRefusalBody))
        {
            return "CardTerminalRefusal";
        }

        if (type.Type == typeof(Pos.CardPaymentResponse))
        {
            return "CardPayment";
        }

        // Feature 013: one card part of the day figures (DayFigures.cardPayments).
        if (type.Type == typeof(Pos.CardPaymentFigure))
        {
            return "DayCardPayment";
        }

        if (type.Type == typeof(Pos.CardPartResponse))
        {
            return "CardPart";
        }

        // Feature 012: the print and receipt schemas (the type names are taken by the label print service's own records).
        if (type.Type == typeof(Receipts.PrintOutcomeResponse))
        {
            return "PrintOutcome";
        }

        if (type.Type == typeof(Receipts.ReceiptPrintStateResponse))
        {
            return "ReceiptPrintResult";
        }

        if (FiscalSchemaName(type.Type) is { } fiscalName)
        {
            return fiscalName;
        }

        return OpenApiOptions.CreateDefaultSchemaReferenceId(type);
    }
}
