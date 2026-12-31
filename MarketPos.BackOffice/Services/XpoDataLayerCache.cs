using System.Collections.Concurrent;
using DevExpress.Xpo;
using DevExpress.Xpo.DB;
using DevExpress.Xpo.Metadata;

namespace MarketPos.BackOffice.Services;

/// <summary>One thread-safe IDataLayer per company connection string.</summary>
public sealed class XpoDataLayerCache
{
    private readonly ConcurrentDictionary<string, IDataLayer> _layers = new(StringComparer.Ordinal);

    public IDataLayer GetOrCreate(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("POS connection string is empty.");
        }

        return _layers.GetOrAdd(connectionString.Trim(), static cs =>
        {
            XPDictionary dictionary = new ReflectionDictionary();
            dictionary.GetDataStoreSchema(
                typeof(Xpo.WebFinArticle),
                typeof(Xpo.WebFinWarehouse),
                typeof(Xpo.WebCfgUnitMeasure),
                typeof(Xpo.WebFinArticleWarehouse),
                typeof(Xpo.WebErpCustomer),
                typeof(Xpo.WebFinDocumentFinanceType),
                typeof(Xpo.WebFinDocumentFinanceMaster),
                typeof(Xpo.WebFinDocumentFinanceDetail),
                typeof(Xpo.WebFinDocumentFinanceDetailReference),
                typeof(Xpo.WebSysUserDetail),
                typeof(Xpo.WebCfgPreferenceParameter),
                typeof(Xpo.WebFinConfigurationPaymentMethod),
                typeof(Xpo.WebCfgConfigurationCurrency),
                typeof(Xpo.WebPosTerminal),
                typeof(Xpo.WebPosWorkSessionPeriod),
                typeof(Xpo.WebPosWorkSessionMovementType),
                typeof(Xpo.WebPosWorkSessionMovement),
                typeof(Xpo.WebPosWorkSessionPeriodTotal),
                typeof(Xpo.WebSysUserProfile),
                typeof(Xpo.WebSysUserPermissionItem),
                typeof(Xpo.WebSysUserPermissionProfile));

            // Never auto-create/alter POS schema from web — thick client owns migrations/seed.
            IDataStore store = XpoDefault.GetConnectionProvider(cs, AutoCreateOption.SchemaAlreadyExists);
            return new ThreadSafeDataLayer(dictionary, store);
        });
    }
}
