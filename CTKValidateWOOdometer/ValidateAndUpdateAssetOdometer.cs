using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;


namespace CTKValidateWOOdometer
{
    public class ValidateAndUpdateAssetOdometer : IPlugin
    {
        private const string TargetEntityName = "msdyn_workorder";
        private const string OdometerField = "ctk_odometerreading";
        private const string AssetLookupField = "msdyn_customerasset";
        private const string AssetEntityName = "msdyn_customerasset";
        private const string AssetLatestOdometerField = "ctkyelo_latestodometer";
        // =================================================

        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var tracing = (ITracingService)serviceProvider.GetService(typeof(ITracingService));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var service = factory.CreateOrganizationService(context.UserId);

            try
            {
                // Prevent loops if this plugin update triggers something else
                if (context.Depth > 1) return;

                if (!string.Equals(context.PrimaryEntityName, TargetEntityName, StringComparison.OrdinalIgnoreCase))
                    return;

                if (!(context.MessageName.Equals("Create", StringComparison.OrdinalIgnoreCase) ||
                      context.MessageName.Equals("Update", StringComparison.OrdinalIgnoreCase)))
                    return;

                if (!context.InputParameters.Contains("Target") || !(context.InputParameters["Target"] is Entity target))
                    return;

                // We need full record values (important on Update because Target may contain partial fields)
                Entity fullTarget;
                if (context.MessageName.Equals("Update", StringComparison.OrdinalIgnoreCase))
                {
                    fullTarget = service.Retrieve(
                        TargetEntityName,
                        target.Id,
                        new ColumnSet(OdometerField, AssetLookupField)
                    );
                }
                else
                {
                    // On create, Target usually contains values, but safer to use it directly
                    fullTarget = target;
                }

                // Get entered odometer
                int? newOdometer = fullTarget.GetAttributeValue<int?>(OdometerField);
                if (!newOdometer.HasValue)
                    return; // nothing to validate

                // Get related asset lookup
                var assetRef = fullTarget.GetAttributeValue<EntityReference>(AssetLookupField);
                if (assetRef == null)
                    return; // no asset selected

                // Retrieve asset current latest odometer (text)
                var asset = service.Retrieve(
                    AssetEntityName,
                    assetRef.Id,
                    new ColumnSet(AssetLatestOdometerField)
                );

                var assetLatestText = asset.GetAttributeValue<string>(AssetLatestOdometerField);

                int assetLatest = 0;
                if (!string.IsNullOrWhiteSpace(assetLatestText))
                {
                    // parse text => int
                    if (!int.TryParse(assetLatestText, out assetLatest))
                    {
                        // if bad data in asset field, block or treat as 0 (choose your rule)
                        throw new InvalidPluginExecutionException(
                            $"Asset Latest Odometer value is not a valid number: '{assetLatestText}'. Please fix the asset record."
                        );
                    }
                }

                // Compare
                if (newOdometer.Value < assetLatest)
                {
                    throw new InvalidPluginExecutionException(
                        $"Odometer Reading ({newOdometer}) cannot be less than Asset Latest Odometer ({assetLatest})."
                    );
                }

                // Update asset latest odometer if new value is >=
                // (update always, or only when greater — choose your preference)
                var assetToUpdate = new Entity(AssetEntityName, assetRef.Id);
                assetToUpdate[AssetLatestOdometerField] = newOdometer.Value.ToString();
                service.Update(assetToUpdate);

                tracing.Trace($"Asset odometer updated to {newOdometer.Value}.");
            }
            catch (InvalidPluginExecutionException)
            {
                throw; // rethrow validation messages
            }
            catch (Exception ex)
            {
                throw new InvalidPluginExecutionException("Odometer validation failed: " + ex.Message, ex);
            }
        }
    }
}
