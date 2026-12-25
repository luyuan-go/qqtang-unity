-- Commerce service schema (PostgreSQL). Applied at startup under an advisory
-- lock, so replicas starting together do not race. The game is not live yet,
-- so this is the first version: no migrations from older layouts.

-- Game UINs this service creates for first-time platform sign-ins. It starts
-- above the local test accounts (1000001, 1000002, ...).
CREATE SEQUENCE IF NOT EXISTS game_uin_seq START WITH 2000000;

-- One row per player. The row is also the per-player lock: every operation
-- that moves this player's money or limits takes it with SELECT ... FOR NO KEY UPDATE.
CREATE TABLE IF NOT EXISTS accounts (
    uin              BIGINT PRIMARY KEY,
    managed_password BOOLEAN NOT NULL,           -- this service created the game account and rotates its password on sign-in
    balance          BIGINT NOT NULL DEFAULT 0,  -- 灵石; negative only after a refund of 灵石 the player had already spent
    created_at       TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- Platform identity -> game account, one to one.
CREATE TABLE IF NOT EXISTS identities (
    provider    TEXT NOT NULL,
    external_id TEXT NOT NULL,
    uin         BIGINT NOT NULL UNIQUE REFERENCES accounts (uin),
    created_at  TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (provider, external_id)
);

-- Every change of a balance, written in the same transaction as the change.
-- UNIQUE (uin, reason, reference) makes each top-up, purchase, refund and
-- claw-back move money at most once, whatever retries happen above it.
CREATE TABLE IF NOT EXISTS ledger (
    id            BIGSERIAL PRIMARY KEY,
    uin           BIGINT NOT NULL REFERENCES accounts (uin),
    delta         BIGINT NOT NULL,
    balance_after BIGINT NOT NULL,
    reason        TEXT NOT NULL CHECK (reason IN ('topup', 'topup_refund', 'purchase', 'gift_clawback')),
    reference     TEXT NOT NULL,
    created_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (uin, reason, reference)
);

-- Real-money top-up orders. created -> paid -> refunded, each step a
-- conditional UPDATE, so a repeated or out-of-order notification changes nothing.
CREATE TABLE IF NOT EXISTS orders (
    id           TEXT PRIMARY KEY,
    uin          BIGINT NOT NULL REFERENCES accounts (uin),
    product_id   TEXT NOT NULL,
    amount_cents BIGINT NOT NULL CHECK (amount_cents > 0),
    spirit       BIGINT NOT NULL CHECK (spirit > 0),
    provider     TEXT NOT NULL,
    provider_txn TEXT,
    state        TEXT NOT NULL CHECK (state IN ('created', 'paid', 'refunded')),
    created_at   TIMESTAMPTZ NOT NULL DEFAULT now(),
    paid_at      TIMESTAMPTZ,
    refunded_at  TIMESTAMPTZ,
    UNIQUE (provider, provider_txn)
);

-- Things bought with 灵石. request_id is the client's idempotency key: a
-- retried request returns the first result instead of charging twice.
CREATE TABLE IF NOT EXISTS purchases (
    id            BIGSERIAL PRIMARY KEY,
    uin           BIGINT NOT NULL REFERENCES accounts (uin),
    request_id    TEXT NOT NULL,
    sku           TEXT NOT NULL,
    price         BIGINT NOT NULL CHECK (price > 0),
    recipient_uin BIGINT NOT NULL REFERENCES accounts (uin), -- the payer unless this is a gift
    item_id       INTEGER NOT NULL DEFAULT 0,                -- cosmetic SKUs
    pass_volume   INTEGER NOT NULL DEFAULT 0,                -- premium-track SKUs; a series SKU leaves both 0, its items carry source 'purchase:<id>'
    sender_name   TEXT NOT NULL DEFAULT '',                  -- the payer's nickname when they sent a gift, shown to its recipient
    clawed_back   BOOLEAN NOT NULL DEFAULT false,            -- gift taken back after the payer's top-up was refunded
    created_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (uin, request_id)
);
CREATE INDEX IF NOT EXISTS purchases_gifts ON purchases (uin, created_at) WHERE recipient_uin <> uin;
CREATE INDEX IF NOT EXISTS purchases_received ON purchases (recipient_uin, id) WHERE recipient_uin <> uin;

-- Desired ownership of each cosmetic this service sold or awarded, plus its
-- delivery state. The sync worker makes the game inventory match `owned`
-- whenever synced_version < version. One row per (player, item) also keeps
-- changes to the same item in order: the worker locks the row while it calls
-- the game, and a newer change bumps version so the row is synced again.
CREATE TABLE IF NOT EXISTS entitlements (
    uin             BIGINT NOT NULL REFERENCES accounts (uin),
    item_id         INTEGER NOT NULL,
    owned           BOOLEAN NOT NULL,
    source          TEXT NOT NULL, -- 'purchase:<id>' or 'pass:<volume>:<tier>:<track>'
    version         BIGINT NOT NULL DEFAULT 1,
    synced_version  BIGINT NOT NULL DEFAULT 0,
    sync_attempts   INTEGER NOT NULL DEFAULT 0,
    next_sync_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
    last_sync_error TEXT NOT NULL DEFAULT '',
    PRIMARY KEY (uin, item_id)
);
CREATE INDEX IF NOT EXISTS entitlements_unsynced ON entitlements (next_sync_at) WHERE synced_version < version;

CREATE TABLE IF NOT EXISTS pass_premium (
    uin         BIGINT NOT NULL REFERENCES accounts (uin),
    volume      INTEGER NOT NULL,
    purchase_id BIGINT NOT NULL REFERENCES purchases (id),
    PRIMARY KEY (uin, volume)
);

CREATE TABLE IF NOT EXISTS pass_claims (
    uin        BIGINT NOT NULL REFERENCES accounts (uin),
    volume     INTEGER NOT NULL,
    tier       INTEGER NOT NULL,
    track      TEXT NOT NULL CHECK (track IN ('free', 'premium')),
    item_id    INTEGER NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (uin, volume, tier, track)
);

-- Rewarded-ad try-ons. They grant nothing: the client shows the item on the
-- player's own screen until expires_at. Kept only to enforce the weekly cap.
CREATE TABLE IF NOT EXISTS ad_rewards (
    uin        BIGINT NOT NULL REFERENCES accounts (uin),
    request_id TEXT NOT NULL,
    item_id    INTEGER NOT NULL,
    expires_at TIMESTAMPTZ NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (uin, request_id)
);
CREATE INDEX IF NOT EXISTS ad_rewards_recent ON ad_rewards (uin, created_at);
