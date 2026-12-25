using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Qqtang.Core.State;

namespace Qqtang.Core.Commerce
{
    public struct CommerceHttpResult
    {
        public int Status; // HTTP status; 0 when no answer arrived
        public string Body;
    }

    /// <summary>Sends one HTTP request. The Unity layer implements it with UnityWebRequest (PC, mobile and WebGL).</summary>
    public interface ICommerceTransport
    {
        Task<CommerceHttpResult> SendAsync(string method, string url, string jsonBody, string bearerToken);
    }

    /// <summary>Any answer other than 2xx. Kind is the service's error kind, or <see cref="Network"/> when no answer arrived.</summary>
    public sealed class CommerceException : Exception
    {
        public const string Network = "network";
        public const string Unauthorized = "unauthorized";
        public const string PriceChanged = "price_changed";
        public readonly string Kind;
        public CommerceException(string kind, string message) : base(message) { Kind = kind; }
    }

    public sealed class CommerceSession
    {
        public uint Uin;
        public string GamePassword; // empty unless the service manages this account's game password
        public string Token;
    }

    public sealed class CommerceItemSku
    {
        public string Sku;
        public ushort ItemId;
        public long Price; // 灵石
    }

    /// <summary>A series: buying it gives whatever of it the player still lacks, for less than one by one. It cannot be a gift.</summary>
    public sealed class CommerceSeries
    {
        public string Sku;
        public string Name;
        public List<ushort> ItemIds = new List<ushort>();
    }

    public sealed class CommerceTopUp
    {
        public string ProductId;
        public long AmountCents;
        public long Spirit;
    }

    public sealed class CommercePassVolume
    {
        public int Volume;
        public string Sku; // buys the premium track
        public long Price;
        public List<ushort> Free = new List<ushort>();    // reward item per tier, 0 = none
        public List<ushort> Premium = new List<ushort>();
    }

    public sealed class CommerceCatalog
    {
        public List<CommerceItemSku> Items = new List<CommerceItemSku>();
        public List<CommerceSeries> Series = new List<CommerceSeries>();
        public int SeriesPercent; // of the shelf prices
        public List<CommerceTopUp> TopUps = new List<CommerceTopUp>();
        public List<CommercePassVolume> PassVolumes = new List<CommercePassVolume>();
        public List<string> PaymentProviders = new List<string>();
        public bool AdsEnabled; // hide the whole rewarded-ad entry when false

        /// <summary>
        /// What a player still lacks of a series, and what that costs one by one (shelfPrice) and together (price).
        /// The service does the same sum (SKU.offer in services/commerce) and refuses a purchase at any other price.
        /// </summary>
        public List<ushort> MissingOf(CommerceSeries series, Predicate<ushort> has, out long shelfPrice, out long price)
        {
            List<ushort> missing = series.ItemIds.FindAll(itemId => !has(itemId));
            shelfPrice = 0;
            foreach (ushort itemId in missing) shelfPrice += Items.Find(sku => sku.ItemId == itemId).Price;
            price = (shelfPrice * SeriesPercent + 99) / 100;
            return missing;
        }

        /// <summary>Every item sold for 灵石 or given by the pass. The sugar-coin shop leaves these out: it would sell them for next to nothing.</summary>
        public HashSet<uint> AllItemIds()
        {
            var ids = new HashSet<uint>();
            foreach (var sku in Items) ids.Add(sku.ItemId);
            foreach (var volume in PassVolumes)
            {
                foreach (ushort itemId in volume.Free) ids.Add(itemId);
                foreach (ushort itemId in volume.Premium) ids.Add(itemId);
            }
            return ids;
        }
    }

    public struct CommerceOwnedItem
    {
        public ushort ItemId;
        public bool Delivered; // the game inventory holds it
    }

    /// <summary>A shop cosmetic shown on the player's own screen only, until ExpiresAtUnix.</summary>
    public struct CommerceTryOn
    {
        public ushort ItemId;
        public long ExpiresAtUnix;
    }

    /// <summary>A cosmetic another player bought for this one.</summary>
    public struct CommerceGift
    {
        public long Id; // later gifts have higher ones
        public uint FromUin;
        public string FromName; // the sender's nickname at the time
        public ushort ItemId;
        public long SentAtUnix;
    }

    public sealed class CommerceMe
    {
        public long Balance; // 灵石; negative after a refund of 灵石 already spent
        public List<CommerceOwnedItem> Items = new List<CommerceOwnedItem>();
        public List<int> PremiumVolumes = new List<int>();
        public List<CommerceGift> GiftsReceived = new List<CommerceGift>(); // the latest ones, newest first
        public int GiftsLeftThisWeek;
        public int AdsLeftThisWeek;
        public List<CommerceTryOn> TryOns = new List<CommerceTryOn>();
    }

    public sealed class CommercePassVolumeState
    {
        public int Volume;
        public long Progress; // 0..120
        public int TiersReached;
        public bool Premium;
        public List<int> ClaimedFree = new List<int>();
        public List<int> ClaimedPremium = new List<int>();
        public int Claimable; // show the red dot only when this is above zero
    }

    public sealed class CommercePass
    {
        public long Points;
        public List<CommercePassVolumeState> Volumes = new List<CommercePassVolumeState>();
    }

    public sealed class CommerceOrder
    {
        public string Id;
        public string ProductId;
        public long AmountCents;
        public long Spirit;
        public string Provider;
        public string State; // created, paid or refunded
    }

    public sealed class CommercePurchase
    {
        public long Id;
        public string Sku;
        public long Price;
        public uint RecipientUin;
        public ushort ItemId;
        public int PassVolume;
        public long Balance; // the payer's balance afterwards
    }

    /// <summary>
    /// Client for the commerce service (services/commerce; API in docs/COMMERCE_SERVICE.md).
    /// The service owns every rule and number. This class only carries requests and parses answers.
    /// Awaits here keep the caller's context on purpose: the Unity transport completes on the main thread, and
    /// a WebGL mini-game has no thread pool for a ConfigureAwait(false) continuation to run on.
    /// </summary>
    public sealed class CommerceClient
    {
        private const int IdempotentAttempts = 3;

        private readonly ICommerceTransport _transport;
        private readonly string _baseUrl;
        private string _token;
        private int _signOuts; // an answer still on its way when the player signs out belongs to the previous session

        public CommerceClient(ICommerceTransport transport, string baseUrl)
        {
            _transport = transport;
            _baseUrl = baseUrl.TrimEnd('/');
        }

        public bool SignedIn => !string.IsNullOrEmpty(_token);

        /// <summary>The account the current or last session belongs to; 0 after <see cref="SignOut"/>.</summary>
        public uint Uin { get; private set; }

        public async Task<CommerceSession> LoginAsync(string provider, string credential)
        {
            var o = await Send("POST", "/v1/auth/login", Json("provider", provider, "credential", credential));
            var session = new CommerceSession { Uin = (uint)Long(o, "uin"), GamePassword = Str(o, "game_password"), Token = Str(o, "token") };
            _token = session.Token;
            Uin = session.Uin;
            return session;
        }

        /// <summary>
        /// Ends the session. Every request still waiting for its answer fails as <see cref="CommerceException.Unauthorized"/>,
        /// so nothing of the previous player can reach the next one who signs in on this device.
        /// </summary>
        public void SignOut()
        {
            _signOuts++;
            _token = null;
            Uin = 0;
        }

        public async Task<CommerceCatalog> GetCatalogAsync()
        {
            var o = await Send("GET", "/v1/catalog", null);
            var catalog = new CommerceCatalog { AdsEnabled = Bool(o, "ads_enabled"), SeriesPercent = (int)Long(o, "series_percent") };
            foreach (var x in Objects(o, "items"))
                catalog.Items.Add(new CommerceItemSku { Sku = Str(x, "sku"), ItemId = (ushort)Long(x, "item_id"), Price = Long(x, "price") });
            foreach (var x in Objects(o, "series"))
            {
                var series = new CommerceSeries { Sku = Str(x, "sku"), Name = Str(x, "name") };
                foreach (long item in Numbers(x, "item_ids")) series.ItemIds.Add((ushort)item);
                catalog.Series.Add(series);
            }
            foreach (var x in Objects(o, "topups"))
                catalog.TopUps.Add(new CommerceTopUp { ProductId = Str(x, "product_id"), AmountCents = Long(x, "amount_cents"), Spirit = Long(x, "spirit") });
            foreach (var x in Objects(o, "pass_volumes"))
            {
                var volume = new CommercePassVolume { Volume = (int)Long(x, "volume"), Sku = Str(x, "sku"), Price = Long(x, "price") };
                foreach (long item in Numbers(x, "free")) volume.Free.Add((ushort)item);
                foreach (long item in Numbers(x, "premium")) volume.Premium.Add((ushort)item);
                catalog.PassVolumes.Add(volume);
            }
            foreach (object provider in Array(o, "payment_providers")) catalog.PaymentProviders.Add(provider as string);
            return catalog;
        }

        public async Task<CommerceMe> GetMeAsync()
        {
            var o = await Send("GET", "/v1/me", null);
            var me = new CommerceMe
            {
                Balance = Long(o, "balance"),
                GiftsLeftThisWeek = (int)Long(o, "gifts_left_this_week"),
                AdsLeftThisWeek = (int)Long(o, "ads_left_this_week"),
            };
            foreach (var x in Objects(o, "items"))
                me.Items.Add(new CommerceOwnedItem { ItemId = (ushort)Long(x, "item_id"), Delivered = Bool(x, "delivered") });
            foreach (long volume in Numbers(o, "premium_volumes")) me.PremiumVolumes.Add((int)volume);
            foreach (var x in Objects(o, "gifts_received"))
                me.GiftsReceived.Add(new CommerceGift
                {
                    Id = Long(x, "id"), FromUin = (uint)Long(x, "from_uin"), FromName = Str(x, "from_name"),
                    ItemId = (ushort)Long(x, "item_id"), SentAtUnix = Long(x, "sent_at"),
                });
            foreach (var x in Objects(o, "try_ons")) me.TryOns.Add(ParseTryOn(x));
            return me;
        }

        public async Task<CommercePass> GetPassAsync() => ParsePass(await Send("GET", "/v1/pass", null));

        /// <summary>Claims every reward reached in a volume, on both tracks at once.</summary>
        public async Task<CommercePass> ClaimPassAsync(int volume) =>
            ParsePass(await Send("POST", "/v1/pass/claim", Json("volume", volume)));

        public async Task<CommerceOrder> CreateOrderAsync(string productId, string provider) =>
            ParseOrder(await Send("POST", "/v1/orders", Json("product_id", productId, "provider", provider)));

        public async Task<CommerceOrder> GetOrderAsync(string orderId) =>
            ParseOrder(await Send("GET", "/v1/orders/" + Uri.EscapeDataString(orderId), null));

        /// <summary>Local tests only: pays a "dev" order the way a payment provider would.</summary>
        public async Task<CommerceOrder> DevPayOrderAsync(string orderId) =>
            ParseOrder(await Send("POST", "/v1/dev/orders/" + Uri.EscapeDataString(orderId) + "/pay", "{}"));

        /// <summary>
        /// Buys a cosmetic, the rest of a series or a premium pass track with 灵石; a non-zero recipientUin makes a cosmetic a gift.
        /// requestId is the idempotency key: make one per player action (see <see cref="NewRequestId"/>). If the
        /// answer is lost, the same key is sent again, so the player pays once however many attempts it takes.
        /// price is the one the player was shown; if it has changed since, the service charges nothing and answers
        /// <see cref="CommerceException.PriceChanged"/>.
        /// </summary>
        public async Task<CommercePurchase> PurchaseAsync(string requestId, string sku, long price, uint recipientUin = 0)
        {
            string body = recipientUin == 0
                ? Json("request_id", requestId, "sku", sku, "price", price)
                : Json("request_id", requestId, "sku", sku, "price", price, "recipient_uin", recipientUin);
            var o = await SendIdempotent("/v1/purchases", body);
            return new CommercePurchase
            {
                Id = Long(o, "id"), Sku = Str(o, "sku"), Price = Long(o, "price"), RecipientUin = (uint)Long(o, "recipient_uin"),
                ItemId = (ushort)Long(o, "item_id"), PassVolume = (int)Long(o, "pass_volume"), Balance = Long(o, "balance"),
            };
        }

        /// <summary>Reports a finished rewarded video and returns the try-on it earns. requestId works as in <see cref="PurchaseAsync"/>.</summary>
        public async Task<CommerceTryOn> RewardAdAsync(string requestId, ushort itemId) =>
            ParseTryOn(await SendIdempotent("/v1/ads/reward", Json("request_id", requestId, "item_id", itemId)));

        public static string NewRequestId() => Guid.NewGuid().ToString("N");

        // A request that carries a request_id is safe to repeat, so a lost answer is simply asked for again.
        private async Task<Dictionary<string, object>> SendIdempotent(string path, string body)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return await Send("POST", path, body);
                }
                catch (CommerceException e) when (e.Kind == CommerceException.Network && attempt < IdempotentAttempts)
                {
                }
            }
        }

        private async Task<Dictionary<string, object>> Send(string method, string path, string body)
        {
            string token = _token;
            int signOuts = _signOuts;
            CommerceHttpResult result = await _transport.SendAsync(method, _baseUrl + path, body, token);
            if (signOuts != _signOuts) throw new CommerceException(CommerceException.Unauthorized, "已退出登录");
            if (result.Status == 0) throw new CommerceException(CommerceException.Network, "商业服没有应答");
            var o = StaticCatalogs.MiniJson.Parse(result.Body) as Dictionary<string, object>;
            if (result.Status >= 200 && result.Status <= 299)
            {
                // Every answer of this API is a JSON object. A 2xx with anything else came from something in
                // between (a Wi-Fi sign-in page, a proxy), so it counts as no answer.
                if (o == null) throw new CommerceException(CommerceException.Network, "商业服应答无效");
                return o;
            }
            string kind = Str(o, "error");
            // Expired: the caller signs in again. A newer session that another request opened meanwhile is kept.
            if (kind == CommerceException.Unauthorized && _token == token) _token = null;
            throw new CommerceException(kind.Length > 0 ? kind : "http_" + result.Status.ToString(CultureInfo.InvariantCulture),
                Str(o, "message").Length > 0 ? Str(o, "message") : "HTTP " + result.Status.ToString(CultureInfo.InvariantCulture));
        }

        private static CommerceTryOn ParseTryOn(Dictionary<string, object> o) =>
            new CommerceTryOn { ItemId = (ushort)Long(o, "item_id"), ExpiresAtUnix = Long(o, "expires_at") };

        private static CommerceOrder ParseOrder(Dictionary<string, object> o) => new CommerceOrder
        {
            Id = Str(o, "id"), ProductId = Str(o, "product_id"), AmountCents = Long(o, "amount_cents"),
            Spirit = Long(o, "spirit"), Provider = Str(o, "provider"), State = Str(o, "state"),
        };

        private static CommercePass ParsePass(Dictionary<string, object> o)
        {
            var pass = new CommercePass { Points = Long(o, "points") };
            foreach (var x in Objects(o, "volumes"))
            {
                var volume = new CommercePassVolumeState
                {
                    Volume = (int)Long(x, "volume"), Progress = Long(x, "progress"), TiersReached = (int)Long(x, "tiers_reached"),
                    Premium = Bool(x, "premium"), Claimable = (int)Long(x, "claimable"),
                };
                foreach (long tier in Numbers(x, "claimed_free")) volume.ClaimedFree.Add((int)tier);
                foreach (long tier in Numbers(x, "claimed_premium")) volume.ClaimedPremium.Add((int)tier);
                pass.Volumes.Add(volume);
            }
            return pass;
        }

        // --- JSON in and out (MiniJson gives long, double, bool, string, List<object>, Dictionary<string, object>) ---

        private static readonly List<object> NoItems = new List<object>();

        private static object Value(Dictionary<string, object> o, string key) =>
            o != null && o.TryGetValue(key, out object v) ? v : null;

        private static long Long(Dictionary<string, object> o, string key)
        {
            object v = Value(o, key);
            return v is long l ? l : v is double d ? (long)d : 0;
        }

        private static string Str(Dictionary<string, object> o, string key) => Value(o, key) as string ?? string.Empty;

        private static bool Bool(Dictionary<string, object> o, string key) => Value(o, key) is bool b && b;

        private static List<object> Array(Dictionary<string, object> o, string key) => Value(o, key) as List<object> ?? NoItems;

        private static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> o, string key)
        {
            foreach (object x in Array(o, key))
                if (x is Dictionary<string, object> item) yield return item;
        }

        private static IEnumerable<long> Numbers(Dictionary<string, object> o, string key)
        {
            foreach (object x in Array(o, key))
                if (x is long l) yield return l;
        }

        /// <summary>Builds a flat JSON object from key, value, key, value... Values are strings or integers.</summary>
        private static string Json(params object[] keysAndValues)
        {
            var sb = new StringBuilder("{");
            for (int i = 0; i < keysAndValues.Length; i += 2)
            {
                if (i > 0) sb.Append(',');
                AppendString(sb, (string)keysAndValues[i]);
                sb.Append(':');
                if (keysAndValues[i + 1] is string s) AppendString(sb, s);
                else sb.Append(Convert.ToString(keysAndValues[i + 1], CultureInfo.InvariantCulture));
            }
            return sb.Append('}').ToString();
        }

        private static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s ?? string.Empty)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            sb.Append('"');
        }
    }
}
