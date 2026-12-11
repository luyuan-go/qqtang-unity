// Command commerce runs the commerce service: platform sign-in, the 灵石
// wallet, purchases, the travel pass, and delivery of cosmetics into the game
// through the game server's GM API. See docs/COMMERCE_SERVICE.md.
//
// The process is stateless. Run as many replicas as the load needs behind any
// HTTP load balancer; they share one PostgreSQL database and one token secret.
package main

import (
	"bytes"
	"context"
	"database/sql"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"log/slog"
	"net/http"
	"os"
	"os/signal"
	"path/filepath"
	"syscall"
	"time"

	_ "github.com/jackc/pgx/v5/stdlib" // registers the "pgx" database/sql driver

	"qqtang/commerce/internal/commerce"
	"qqtang/commerce/internal/gm"
	"qqtang/commerce/internal/httpapi"
	"qqtang/commerce/internal/payment"
)

type config struct {
	Environment   string `json:"environment"` // "development" or "production"
	ListenAddress string `json:"listen_address"`
	DatabaseURL   string `json:"database_url"` // env COMMERCE_DATABASE_URL overrides
	TokenSecret   string `json:"token_secret"` // env COMMERCE_TOKEN_SECRET overrides; at least 32 bytes, the same on every replica
	CatalogPath   string `json:"catalog_path"` // relative paths are resolved against the config file
	AdsEnabled    bool   `json:"ads_enabled"`  // rewarded-ad try-ons; off unless set
	SyncWorkers   int    `json:"sync_workers"` // delivery workers per replica; default 2
	GM            struct {
		BaseURL  string `json:"base_url"`
		Username string `json:"username"`
		Password string `json:"password"` // env COMMERCE_GM_PASSWORD overrides
	} `json:"gm"`
	DevPaymentSecret string `json:"dev_payment_secret"` // development only
}

func loadConfig(path string) (config, error) {
	var cfg config
	data, err := os.ReadFile(path)
	if err != nil {
		return cfg, err
	}
	decoder := json.NewDecoder(bytes.NewReader(data))
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&cfg); err != nil {
		return cfg, fmt.Errorf("decode %s: %w", path, err)
	}
	if cfg.Environment == "production" && cfg.TokenSecret != "" {
		// Whoever reads the file could forge any player's session, and an example value is easy to ship by mistake.
		return cfg, errors.New("in production set the token secret with COMMERCE_TOKEN_SECRET, not in the config file")
	}
	for name, field := range map[string]*string{
		"COMMERCE_DATABASE_URL": &cfg.DatabaseURL, "COMMERCE_TOKEN_SECRET": &cfg.TokenSecret, "COMMERCE_GM_PASSWORD": &cfg.GM.Password,
	} {
		if value := os.Getenv(name); value != "" {
			*field = value
		}
	}
	if cfg.SyncWorkers <= 0 {
		cfg.SyncWorkers = 2
	}
	if cfg.CatalogPath != "" && !filepath.IsAbs(cfg.CatalogPath) {
		cfg.CatalogPath = filepath.Join(filepath.Dir(path), cfg.CatalogPath)
	}
	switch {
	case cfg.Environment != "development" && cfg.Environment != "production":
		return cfg, errors.New(`environment must be "development" or "production"`)
	case cfg.ListenAddress == "" || cfg.DatabaseURL == "" || cfg.CatalogPath == "" || cfg.GM.BaseURL == "":
		return cfg, errors.New("listen_address, database_url, catalog_path and gm.base_url are required")
	case len(cfg.TokenSecret) < 32:
		return cfg, errors.New("token_secret must be at least 32 bytes")
	case cfg.Environment == "production" && cfg.DevPaymentSecret != "":
		return cfg, errors.New("dev_payment_secret is refused in production")
	case cfg.Environment == "development" && cfg.DevPaymentSecret == "":
		return cfg, errors.New("development needs dev_payment_secret for the dev payment provider")
	}
	return cfg, nil
}

func main() {
	configPath := flag.String("config", "commerce.json", "path to the service configuration")
	flag.Parse()
	log := slog.New(slog.NewJSONHandler(os.Stdout, nil))
	if err := run(*configPath, log); err != nil {
		log.Error("commerce service stopped", "error", err)
		os.Exit(1)
	}
}

func run(configPath string, log *slog.Logger) error {
	cfg, err := loadConfig(configPath)
	if err != nil {
		return err
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	db, err := sql.Open("pgx", cfg.DatabaseURL)
	if err != nil {
		return err
	}
	defer db.Close()
	db.SetMaxOpenConns(20)
	db.SetConnMaxIdleTime(5 * time.Minute)
	if err := commerce.Migrate(ctx, db); err != nil {
		return err
	}

	game := &gm.Client{BaseURL: cfg.GM.BaseURL, Username: cfg.GM.Username, Password: cfg.GM.Password, HTTP: &http.Client{Timeout: 10 * time.Second}}
	catalog, err := commerce.LoadCatalog(cfg.CatalogPath)
	if err != nil {
		return err
	}
	gameItems, err := game.Items(ctx)
	if err != nil {
		return fmt.Errorf("read the game's item catalog to check ours: %w", err)
	}
	if err := catalog.Validate(gameItems); err != nil {
		return fmt.Errorf("catalog %s: %w", cfg.CatalogPath, err)
	}

	// Real sign-in and payment adapters are added here once their merchant accounts exist.
	var identities []commerce.IdentityProvider
	var payments []payment.Provider
	giftMinAccountAge := commerce.GiftMinAccountAge
	if cfg.Environment == "development" {
		identities = append(identities, commerce.DevIdentity{})
		payments = append(payments, payment.Dev{Secret: []byte(cfg.DevPaymentSecret)})
		giftMinAccountAge = 0 // local tests gift from accounts made minutes ago
	}
	if len(identities) == 0 {
		return errors.New("no sign-in provider is configured: production needs a real identity adapter before it can serve anyone")
	}
	service := commerce.New(commerce.Options{
		DB: db, Game: game, Catalog: catalog, TokenSecret: []byte(cfg.TokenSecret), Identities: identities,
		AdsEnabled: cfg.AdsEnabled, GiftMinAccountAge: giftMinAccountAge, Logger: log,
	})
	for range cfg.SyncWorkers {
		go service.RunSyncWorker(ctx)
	}

	server := &http.Server{
		Addr: cfg.ListenAddress, Handler: httpapi.Handler(service, []byte(cfg.TokenSecret), payments, log),
		ReadHeaderTimeout: 5 * time.Second, ReadTimeout: 15 * time.Second, WriteTimeout: 30 * time.Second, IdleTimeout: time.Minute,
	}
	failed := make(chan error, 1)
	go func() { failed <- server.ListenAndServe() }()
	log.Info("commerce service listening", "address", cfg.ListenAddress, "environment", cfg.Environment)
	select {
	case err := <-failed:
		return err
	case <-ctx.Done():
	}
	shutdownCtx, cancel := context.WithTimeout(context.Background(), 15*time.Second)
	defer cancel()
	return server.Shutdown(shutdownCtx)
}
