-- Initial schema. Entities are stored in one table (document style): every synchronised
-- entity has a unique, ever increasing rev and a tombstone flag (contract 4.1).
CREATE TABLE meta (
    key   text PRIMARY KEY,
    value text NOT NULL
);

CREATE SEQUENCE rev_seq START 1;

CREATE TABLE entities (
    entity_type    text        NOT NULL,
    id             uuid        NOT NULL,
    rev            bigint      NOT NULL,
    deleted        boolean     NOT NULL DEFAULT false,
    purged         boolean     NOT NULL DEFAULT false,
    trash_root     boolean     NOT NULL DEFAULT false,
    cascade_group  uuid        NULL,
    deleted_at     timestamptz NULL,
    deleted_device text        NULL,
    created_at     timestamptz NOT NULL,
    updated_at     timestamptz NOT NULL,
    short_code     text        NULL,
    data           jsonb       NOT NULL DEFAULT '{}'::jsonb,
    PRIMARY KEY (entity_type, id)
);
CREATE UNIQUE INDEX ux_entities_rev ON entities (rev);
CREATE UNIQUE INDEX ux_entities_short_code ON entities (entity_type, short_code) WHERE short_code IS NOT NULL;
CREATE INDEX ix_entities_cascade_group ON entities (cascade_group) WHERE cascade_group IS NOT NULL;
CREATE INDEX ix_entities_trash ON entities (deleted_at) WHERE trash_root AND deleted AND NOT purged;
CREATE INDEX ix_entities_item_id ON entities (entity_type, (data->>'itemId'));
CREATE INDEX ix_entities_parent_id ON entities (entity_type, (data->>'parentId'));
CREATE INDEX ix_entities_owner_id ON entities (entity_type, (data->>'ownerId'));
CREATE INDEX ix_entities_category_id ON entities (entity_type, (data->>'categoryId'));
CREATE INDEX ix_entities_project_id ON entities (entity_type, (data->>'projectId'));
CREATE INDEX ix_entities_location_id ON entities (entity_type, (data->>'locationId'));
CREATE INDEX ix_entities_uom_id ON entities (entity_type, (data->>'uomId'));
CREATE INDEX ix_entities_sha256 ON entities (entity_type, (data->>'sha256'));
CREATE INDEX ix_entities_tag_ids ON entities USING gin ((data->'tagIds'));
CREATE INDEX ix_entities_attributes ON entities USING gin ((data->'attributes'));

CREATE TABLE mutations (
    id         uuid        PRIMARY KEY,
    result     jsonb       NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_mutations_created ON mutations (created_at);

CREATE TABLE history (
    id          bigserial   PRIMARY KEY,
    rev         bigint      NOT NULL,
    entity_type text        NOT NULL,
    entity_id   uuid        NOT NULL,
    at          timestamptz NOT NULL,
    occurred_at timestamptz NOT NULL,
    client_id   text        NULL,
    device_name text        NULL,
    origin      text        NOT NULL,
    action      text        NOT NULL,
    changes     jsonb       NOT NULL DEFAULT '[]'::jsonb
);
CREATE INDEX ix_history_entity ON history (entity_type, entity_id, id DESC);

CREATE TABLE outbox (
    id            bigserial   PRIMARY KEY,
    type          text        NOT NULL,
    payload       jsonb       NOT NULL,
    created_at    timestamptz NOT NULL DEFAULT now(),
    dispatched_at timestamptz NULL
);
CREATE INDEX ix_outbox_pending ON outbox (id) WHERE dispatched_at IS NULL;

CREATE TABLE jobs (
    id              uuid        PRIMARY KEY,
    kind            text        NOT NULL,
    payload         jsonb       NOT NULL,
    status          text        NOT NULL,
    attempts        int         NOT NULL DEFAULT 0,
    next_attempt_at timestamptz NOT NULL DEFAULT now(),
    done            bigint      NOT NULL DEFAULT 0,
    total           bigint      NOT NULL DEFAULT 0,
    result          jsonb       NULL,
    error           text        NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_jobs_queue ON jobs (status, next_attempt_at);

CREATE TABLE tokens (
    token_hash  text        PRIMARY KEY,
    fingerprint text        NOT NULL,
    client_id   text        NULL,
    device_name text        NULL,
    created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE backups (
    id         uuid        PRIMARY KEY,
    file_name  text        NOT NULL,
    created_at timestamptz NOT NULL,
    size_bytes bigint      NOT NULL,
    kind       text        NOT NULL
);
