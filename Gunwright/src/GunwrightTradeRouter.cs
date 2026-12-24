using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.DI.Routing;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Trade;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Commerce;

namespace Gunwright;

/// <summary>
/// Takes over the "TradingConfirm" item event so Tarcoins bought from Gunwright go straight into the
/// account balance. The trade itself still runs through SPT's own trade code; afterwards the coins are
/// taken out of the inventory and the response is changed so the client never keeps the coin.
/// Registered ahead of SPT's TradeItemEventRouter, which only runs the first router that claims an action.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers - 1)]
public class GunwrightTradeRouter(
    TradeCallbacks tradeCallbacks,
    GunwrightRefresher refresher,
    TarcoinStoreService tarcoinStoreService,
    ISptLogger<GunwrightTradeRouter> logger
) : ItemEventRouter(
    [
        new ItemRouteAction<ProcessBaseTradeRequestData>(
            ItemEventActions.TRADING_CONFIRM,
            async (url, pmcData, body, sessionID, output, cancellationToken) =>
            {
                var response = await tradeCallbacks.ProcessTrade(pmcData, body, sessionID);
                await DepositTarcoinPurchase(
                    pmcData, body, sessionID, response, refresher, tarcoinStoreService, logger);
                return response;
            })
    ]
)
{
    private static async Task DepositTarcoinPurchase(
        PmcData pmcData,
        ProcessBaseTradeRequestData body,
        MongoId sessionId,
        ItemEventRouterResponse response,
        GunwrightRefresher refresher,
        TarcoinStoreService tarcoinStoreService,
        ISptLogger<GunwrightTradeRouter> logger)
    {
        try
        {
            if (body is not ProcessBuyTradeRequestData buy
                || buy.TransactionId.ToString() != refresher.GetTraderIdString()
                || !refresher.IsTarcoinOfferId(buy.ItemId.ToString())
                || response.Warnings is { Count: > 0 })
            {
                return;
            }

            var coinIds = pmcData.Inventory?.Items?
                .Where(item => item.Template == ItemTpl.MONEY_TARCOIN)
                .Select(item => item.Id)
                .ToHashSet() ?? [];
            if (coinIds.Count == 0)
            {
                return;
            }

            // Removes the coin items (bought now or carried from before) and credits their stack sizes
            var deposited = await tarcoinStoreService.DepositCarriedTarcoinsAsync(sessionId, pmcData);

            // Tell the client: coins it was about to receive are dropped from the "new" list,
            // coins it already had are sent as deletions
            var profileChange = response.ProfileChanges?.GetValueOrDefault(sessionId)
                                ?? response.ProfileChanges?.Values.FirstOrDefault();
            if (profileChange is not null)
            {
                profileChange.Items ??= new ItemChanges();
                var items = profileChange.Items;
                var notYetOnClient = items.NewItems?
                    .Where(item => coinIds.Contains(item.Id))
                    .Select(item => item.Id)
                    .ToHashSet() ?? [];

                items.NewItems?.RemoveAll(item => coinIds.Contains(item.Id));
                items.ChangedItems?.RemoveAll(item => coinIds.Contains(item.Id));
                items.DeletedItems ??= [];
                items.DeletedItems.AddRange(coinIds
                    .Where(id => !notYetOnClient.Contains(id))
                    .Select(id => new DeletedItem { Id = id }));
            }

            logger.Success(
                $"[Gunwright]: Deposited {deposited} Tarcoin(s). Balance: {tarcoinStoreService.GetBalance(sessionId)}");
        }
        catch (Exception ex)
        {
            logger.Error($"[Gunwright]: Failed to deposit purchased Tarcoins: {ex}");
        }
    }
}
