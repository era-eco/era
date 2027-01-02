/* ERA Forge Starter — zero-dependency client-side ZIP builder & live preview controller.
 * Follows the draft designs in Framework/FORGE.md and Framework/ICA.md.
 * No external requests, no analytics, no cookies.
 */
(function () {
  'use strict';

  var utf8 = new TextEncoder();

  // ---- CRC-32 (IEEE 802.3) ----
  var CRC_TABLE = (function () {
    var table = new Uint32Array(256);
    for (var i = 0; i < 256; i++) {
      var c = i;
      for (var k = 0; k < 8; k++) {
        c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
      }
      table[i] = c >>> 0;
    }
    return table;
  })();

  function crc32(bytes) {
    var c = 0xffffffff;
    for (var i = 0; i < bytes.length; i++) {
      c = CRC_TABLE[(c ^ bytes[i]) & 0xff] ^ (c >>> 8);
    }
    return (c ^ 0xffffffff) >>> 0;
  }

  // ---- Zero-dependency ZIP writer (STORE method 0, deterministic DOS timestamp) ----
  function buildZip(files) {
    var localParts = [];
    var centralParts = [];
    var offset = 0;
    // Fixed DOS date/time: 2026-01-01 00:00:00 UTC for reproducible archives
    var dosTime = 0x0000;
    var dosDate = ((2026 - 1980) << 9) | (1 << 5) | 1;

    for (var i = 0; i < files.length; i++) {
      var nameBytes = utf8.encode(files[i].path);
      var dataBytes = utf8.encode(files[i].content);
      var crc = crc32(dataBytes);
      var size = dataBytes.length;

      // Local file header (30 bytes + filename)
      var lh = new ArrayBuffer(30);
      var lv = new DataView(lh);
      lv.setUint32(0, 0x04034b50, true); // signature
      lv.setUint16(4, 20, true);         // version needed (2.0)
      lv.setUint16(6, 0x0800, true);     // general purpose bit flag (UTF-8)
      lv.setUint16(8, 0, true);          // compression method (STORE)
      lv.setUint16(10, dosTime, true);
      lv.setUint16(12, dosDate, true);
      lv.setUint32(14, crc, true);
      lv.setUint32(18, size, true);      // compressed size
      lv.setUint32(22, size, true);      // uncompressed size
      lv.setUint16(26, nameBytes.length, true);
      lv.setUint16(28, 0, true);         // extra field length

      localParts.push(new Uint8Array(lh), nameBytes, dataBytes);

      // Central directory header (46 bytes + filename)
      var ch = new ArrayBuffer(46);
      var cv = new DataView(ch);
      cv.setUint32(0, 0x02014b50, true); // signature
      cv.setUint16(4, 20, true);         // version made by
      cv.setUint16(6, 20, true);         // version needed
      cv.setUint16(8, 0x0800, true);     // UTF-8 flag
      cv.setUint16(10, 0, true);         // STORE
      cv.setUint16(12, dosTime, true);
      cv.setUint16(14, dosDate, true);
      cv.setUint32(16, crc, true);
      cv.setUint32(20, size, true);
      cv.setUint32(24, size, true);
      cv.setUint16(28, nameBytes.length, true);
      cv.setUint16(30, 0, true);         // extra length
      cv.setUint16(32, 0, true);         // comment length
      cv.setUint16(34, 0, true);         // disk number
      cv.setUint16(36, 0, true);         // internal attrs
      cv.setUint32(38, 0, true);         // external attrs
      cv.setUint32(42, offset, true);    // local header offset

      centralParts.push(new Uint8Array(ch), nameBytes);
      offset += 30 + nameBytes.length + size;
    }

    var cdSize = 0;
    for (var j = 0; j < centralParts.length; j++) {
      cdSize += centralParts[j].length;
    }

    // End of central directory record (22 bytes)
    var eocd = new ArrayBuffer(22);
    var ev = new DataView(eocd);
    ev.setUint32(0, 0x06054b50, true);
    ev.setUint16(4, 0, true);
    ev.setUint16(6, 0, true);
    ev.setUint16(8, files.length, true);
    ev.setUint16(10, files.length, true);
    ev.setUint32(12, cdSize, true);
    ev.setUint32(16, offset, true);
    ev.setUint16(20, 0, true);

    var allParts = localParts.concat(centralParts, [new Uint8Array(eocd)]);
    return new Blob(allParts, { type: 'application/zip' });
  }

  // ---- Helpers ----
  function sanitizeSlug(raw, fallback) {
    var s = String(raw || '').toLowerCase().replace(/[^a-z0-9_-]+/g, '-').replace(/^-+|-+$/g, '');
    return s || fallback;
  }

  var ERA_RESERVED_KEYWORDS = new Set([
    'function', 'using', 'and', 'returns', 'return', 'print', 'int', 'long', 'float', 'double',
    'bool', 'byte', 'short', 'char', 'void', 'end', 'true', 'false', 'if', 'else', 'loop',
    'for', 'while', 'break', 'continue', 'list', 'type', 'set', 'new', 'null', 'use',
    'static', 'const', 'try', 'catch', 'finally', 'throw', 'throws', 'fail', 'public',
    'private', 'protected', 'interface', 'implements', 'enum', 'extends', 'abstract',
    'override', 'super', 'final', 'match', 'class', 'async', 'await', 'package', 'import',
    'own', 'move', 'borrow', 'with', 'this', 'is', 'as', 'in', 'from', 'to', 'until', 'step'
  ]);

  function validateState(state) {
    var issues = [];
    var seenEntities = Object.create(null);
    var seenHooks = Object.create(null);
    var intents = new Set();
    for (var i = 0; i < state.entities.length; i++) {
      var ent = state.entities[i];
      var entName = sanitizeIdent(ent.name, '');
      if (!entName) {
        issues.push('Entity #' + (i + 1) + ' must have a valid identifier name.');
        continue;
      }
      var entKey = entName.toLowerCase();
      if (ERA_RESERVED_KEYWORDS.has(entKey)) {
        issues.push('Entity name "' + entName + '" is a reserved ERA keyword.');
      }
      if (seenEntities[entKey]) {
        issues.push('Duplicate entity name "' + entName + '".');
      }
      seenEntities[entKey] = true;

      var seenFields = Object.create(null);
      for (var f = 0; f < ent.fields.length; f++) {
        var rawField = String(ent.fields[f].name || '').trim();
        var fieldName = toSnake(rawField);
        if (!rawField) {
          issues.push(entName + ': field #' + (f + 1) + ' must have a name.');
          continue;
        }
        // Validate the emitted spelling. For example, "_123abc" becomes "123abc".
        if (!/^[a-z_][a-z0-9_]*$/.test(fieldName) || !/[a-zA-Z0-9]/.test(rawField)) {
          issues.push(entName + ': field "' + rawField + '" must produce an identifier starting with a letter.');
          continue;
        }
        if (ERA_RESERVED_KEYWORDS.has(fieldName.toLowerCase())) {
          issues.push(entName + ': field "' + fieldName + '" is a reserved ERA keyword.');
        }
        if (seenFields[fieldName.toLowerCase()]) {
          issues.push(entName + ': duplicate field "' + fieldName + '".');
        }
        seenFields[fieldName.toLowerCase()] = true;
      }

      for (var a = 0; a < ent.actions.length; a++) {
        var act = ent.actions[a];
        if (state.modules['ica.actions']) {
          var intent = toSnake(act.name) + '_' + toSnake(entName);
          if (!/[a-zA-Z]/.test(act.name)) issues.push(entName + ': enter an action name for ICA.');
          if (intents.has(intent)) issues.push('Duplicate ICA intent ' + intent + '.');
          intents.add(intent);
        }
        var hookName = sanitizeIdent(act.hook, 'can' + capitalize(toSnake(act.name)));
        var hookKey = hookName.toLowerCase();
        if (ERA_RESERVED_KEYWORDS.has(hookKey)) {
          issues.push(entName + ': hook "' + hookName + '" is a reserved ERA keyword.');
        }
        if (seenHooks[hookKey]) {
          issues.push('Duplicate hook "' + hookName + '" (would overwrite src/hooks/' + hookName + '.era).');
        }
        seenHooks[hookKey] = true;
      }
    }
    if (state.modules['ica.actions'] && !intents.size) {
      issues.push('Add an entity action to generate an ICA contract.');
    }
    return issues;
  }

  function sanitizeIdent(raw, fallback) {
    var s = String(raw || '').replace(/[^a-zA-Z0-9_]/g, '');
    if (!s) { return fallback; }
    if (/^[0-9]/.test(s)) { s = '_' + s; }
    return s;
  }

  function capitalize(s) {
    if (!s) { return 'Item'; }
    return s.charAt(0).toUpperCase() + s.slice(1);
  }

  function toSnake(s) {
    return String(s || '')
      .replace(/([a-z0-9])([A-Z])/g, '$1_$2')
      .replace(/[^a-zA-Z0-9]+/g, '_')
      .replace(/^_+|_+$/g, '')
      .toLowerCase() || 'field';
  }

  function eraTypeFor(fieldType) {
    switch (fieldType) {
      case 'integer': return 'long';
      case 'decimal': return 'double';
      case 'boolean': return 'bool';
      case 'timestamp': return 'String';
      case 'uuid': return 'String';
      default: return 'String';
    }
  }

  function javaTypeFor(fieldType) {
    switch (fieldType) {
      case 'integer': return 'Long';
      case 'decimal': return 'BigDecimal';
      case 'boolean': return 'Boolean';
      case 'timestamp': return 'Instant';
      case 'uuid': return 'UUID';
      default: return 'String';
    }
  }

  function pyTypeFor(fieldType) {
    switch (fieldType) {
      case 'integer': return 'int';
      case 'decimal': return 'Decimal';
      case 'boolean': return 'bool';
      case 'timestamp': return 'datetime';
      case 'uuid': return 'UUID';
      default: return 'str';
    }
  }

  // ---- Application state ----
  var MODULES = [
    { id: 'era.data', label: 'era.data', kind: 'Core EDK', desc: 'JSON, CSV, INI, TOML, XML, and HTTP codecs bundled in every EDK install.', checked: true },
    { id: 'era.logging', label: 'era.logging', kind: 'Core EDK', desc: 'Structured logging levels and diagnostic formatting.', checked: true },
    { id: 'era.security', label: 'era.security', kind: 'Core EDK', desc: 'SHA-256, SHA-512, HMAC-SHA256, Base64, and UUID v4.', checked: false },
    { id: 'web.router', label: 'web.router', kind: 'Nebula', desc: 'ERA Router matches routes and handles path parameters, queries and JSON responses in process.', checked: true },
    { id: 'data.validate', label: 'data.validate', kind: 'Nebula', desc: 'Declarative field, record, and table schema validation.', checked: true },
    { id: 'test.pytest', label: 'test.pytest', kind: 'Nebula', desc: 'Expressive test runner, parameterized cases, and assertions.', checked: true },
    { id: 'ica.actions', label: 'ICA action contracts', kind: 'Open Spec Draft', desc: 'Generate ica/0.1 drafts for your actions. Review permissions and approval rules before implementation.', checked: false }
  ];

  var FIELD_TYPES = ['string', 'integer', 'decimal', 'boolean', 'timestamp', 'uuid'];

  var state = {
    serviceName: 'my-service',
    version: '0.1.0',
    description: 'A starter service for managing records.',
    target: 'era',
    modules: {
      'era.data': true,
      'era.logging': true,
      'era.security': false,
      'web.router': true,
      'data.validate': true,
      'test.pytest': true,
      'ica.actions': false
    },
    entities: [
      {
        name: 'Record',
        operations: { read: true, list: true, create: false, update: false, delete: false },
        fields: [
          { name: 'id', type: 'string', primaryKey: true, required: true },
          { name: 'name', type: 'string', primaryKey: false, required: true },
          { name: 'created_at', type: 'timestamp', primaryKey: false, required: true },
        ],
        actions: [
          { name: 'archive', permission: '', hook: 'canArchive' }
        ]
      }
    ],
    activeFilePath: 'forge.json'
  };

  // ---- Project file generator ----
  function generateFiles(state) {
    var slug = sanitizeSlug(state.serviceName, 'my-service');
    var target = state.target;
    var root = slug + '/';
    var files = [];

    var enabledModules = [];
    for (var m = 0; m < MODULES.length; m++) {
      if (state.modules[MODULES[m].id] && MODULES[m].id !== 'ica.actions') {
        enabledModules.push(MODULES[m].id);
      }
    }
    var includeIca = Boolean(state.modules['ica.actions']);

    var forgeSpec = {
      schemaVersion: 1,
      service: slug,
      version: (state.version || '0.1.0').trim(),
      description: (state.description || '').trim(),
      target: target,
      modules: enabledModules,
      ica: includeIca ? { protocol: 'ica/0.1', intents: [] } : null,
      entities: state.entities.map(function (ent) {
        var ops = [];
        ['read', 'list', 'create', 'update', 'delete'].forEach(function (op) {
          if (ent.operations[op]) { ops.push(op); }
        });
        return {
          name: sanitizeIdent(ent.name, 'Entity'),
          fields: ent.fields.map(function (f) {
            var obj = { name: toSnake(f.name), type: f.type };
            if (f.primaryKey) { obj.primaryKey = true; }
            if (f.required) { obj.required = true; }
            return obj;
          }),
          operations: ops,
          actions: ent.actions.map(function (a) {
            return {
              name: toSnake(a.name),
              permission: (a.permission || '').trim() || toSnake(ent.name) + '.' + toSnake(a.name),
              hook: sanitizeIdent(a.hook, 'can' + capitalize(toSnake(a.name)))
            };
          })
        };
      })
    };

    var contracts = [];
    if (includeIca) {
      forgeSpec.entities.forEach(function (entity) {
        entity.actions.forEach(function (action) {
          var intent = action.name + '_' + toSnake(entity.name);
          forgeSpec.ica.intents.push(intent);
          var path = 'generated/contracts/ica.' + intent + '.json';
          var contract = {
            protocol: 'ica/0.1',
            status: 'draft_example',
            intent: intent,
            intent_version: '1.0',
            input_schema: {
              type: 'object',
              properties: { target_id: { type: 'string', minLength: 1 } },
              required: ['target_id'],
              additionalProperties: false
            },
            selection: entity.name + ' identified by target_id within the caller’s authorized scope',
            preconditions: ['target_unchanged', 'permission_checked', action.hook],
            effect_types: [action.permission],
            approval: 'explicit_human',
            recovery_window_seconds: 86400
          };
          contracts.push({ path: root + path, displayPath: path, content: JSON.stringify(contract, null, 2) + '\n' });
        });
      });
    }

    files.push({
      path: root + 'forge.json',
      displayPath: 'forge.json',
      content: JSON.stringify(forgeSpec, null, 2) + '\n'
    });

    files.push.apply(files, contracts);

    // Developer-owned hooks
    if (target === 'era') {
      var hookBlocks = [];
      forgeSpec.entities.forEach(function (ent) {
        var entName = sanitizeIdent(ent.name, 'Entity');
        ent.actions.forEach(function (a) {
          var hookName = sanitizeIdent(a.hook, 'can' + capitalize(toSnake(a.name)));
          var fileRel = 'src/hooks/' + hookName + '.era';
          var code = [
            '// Developer-owned business rule hook for ' + entName + '.' + toSnake(a.name),
            '// Required permission to enforce: ' + (a.permission || 'policy.required'),
            '// Note: This starter skeleton illustrates the proposed ERA Forge hook contract.',
            '',
            'type ' + hookName + 'Hook {',
            '    function check using String entityId and String actorId and int revision returns bool {',
            '        // Check whether the caller can perform this action.',
            '        if entityId.length == 0 {',
            '            return false;',
            '        }',
            '        if revision < 0 {',
            '            return false;',
            '        }',
            '        return true;',
            '    }',
            '}',
            ''
          ].join('\n');
          files.push({ path: root + fileRel, displayPath: fileRel, content: code });
          hookBlocks.push(hookName);
        });
      });

      // Starter service model file
      var modelLines = [
        '// Starter ERA models mirroring forge.json (' + slug + ')',
        '// Developer-owned starter until the ERA Forge CLI generator lands.',
        ''
      ];
      var useRouter = enabledModules.indexOf('web.router') !== -1;
      if (useRouter) modelLines.push('use Router', '');
      state.entities.forEach(function (ent) {
        var entName = sanitizeIdent(ent.name, 'Entity');
        modelLines.push('type ' + entName + ' {');
        ent.fields.forEach(function (f) {
          modelLines.push('    ' + eraTypeFor(f.type) + ' ' + toSnake(f.name) + ';');
        });
        modelLines.push('}');
        modelLines.push('');
      });
      modelLines.push('type ' + capitalize(sanitizeIdent(slug, 'Service')) + 'Main {');
      if (useRouter) {
        modelLines.push('    static function handleHttp using String method, String path and String body returns String {');
        modelLines.push('        RouterApp app = Router.app("' + slug + '", "1");');
        modelLines.push('        app.getFn("/health", (req) => Router.okJson("{\\"status\\":\\"ok\\",\\"service\\":\\"' + slug + '\\"}"));');
        modelLines.push('        app.getFn("/", (req) => Router.okJson("{\\"service\\":\\"' + slug + '\\",\\"bodyBytes\\":" + body.length + "}"));');
        modelLines.push('        return app.dispatch(method, path, body).toHttp11();');
        modelLines.push('    }');
        modelLines.push('');
      }
      modelLines.push('    function main {');
      modelLines.push('        print "ERA Forge starter loaded: ' + slug + '";');
      if (useRouter) {
        modelLines.push('        // Exercise a local route without opening a network port.');
        modelLines.push('        RouterApp app = Router.app("' + slug + '", "1");');
        modelLines.push('        app.getFn("/health", (req) => Router.okJson("{}"));');
        modelLines.push('        print app.dispatch("GET", "/health", "").status();');
      }
      modelLines.push('    }');
      modelLines.push('}');
      modelLines.push('');
      files.push({
        path: root + 'src/services/main.era',
        displayPath: 'src/services/main.era',
        content: modelLines.join('\n')
      });

      var dockerLines = [
        '# syntax=docker/dockerfile:1',
        'ARG ERA_IMAGE=era-runtime:0.3.0',
        'FROM ${ERA_IMAGE}',
        'ENTRYPOINT ["era"]',
        'WORKDIR /app',
        'COPY . .'
      ];
      if (useRouter) {
        dockerLines.push('RUN era load router --offline');
        dockerLines.push('RUN erac --check --strict src/services/main.era && era build src/services/main.era -o /app/app.erab');
        dockerLines.push('EXPOSE 8080');
        dockerLines.push('CMD ["serve", "/app/app.erab", "--host", "0.0.0.0", "--port", "8080"]');
      } else {
        dockerLines.push('RUN erac --check --strict src/services/main.era && era build src/services/main.era -o /app/app.erab');
        dockerLines.push('CMD ["/app/app.erab"]');
      }
      files.push({
        path: root + 'Dockerfile',
        displayPath: 'Dockerfile',
        content: dockerLines.join('\n') + '\n'
      });
      files.push({
        path: root + '.dockerignore',
        displayPath: '.dockerignore',
        content: '.git\n.forge\ndist/\nbuild/\n*.erab\n'
      });
      var composeLines = [
        'services:',
        '  ' + slug + ':',
        '    build:',
        '      context: .',
        '      args:',
        '        ERA_IMAGE: ${ERA_IMAGE:-era-runtime:0.3.0}'
      ];
      if (useRouter) {
        composeLines.push('    ports:');
        composeLines.push('      - "127.0.0.1:8080:8080"');
        composeLines.push('    environment:');
        composeLines.push('      HOST: "0.0.0.0"');
        composeLines.push('      PORT: "8080"');
      }
      if (useRouter) { composeLines.push('    restart: unless-stopped'); }
      files.push({
        path: root + 'compose.yaml',
        displayPath: 'compose.yaml',
        content: composeLines.join('\n') + '\n'
      });

      // Optional Cosmos manifest hint for Nebula modules
      var nebDeps = enabledModules.filter(function (id) { return !id.startsWith('era.'); });
      var cosmosHint = [
        '# Suggested local Cosmos setup for ' + slug,
        '# Run from your project directory after extracting this archive:',
        ''
      ];
      if (nebDeps.length > 0) {
        cosmosHint.push('era load ' + nebDeps.map(function (id) { return id.split('.').pop(); }).join(' '));
      } else {
        cosmosHint.push('# No external Nebulae selected (uses Core EDK modules only).');
      }
      cosmosHint.push('era check --strict src/services/main.era');
      cosmosHint.push('era run src/services/main.era');
      cosmosHint.push('');
      files.push({
        path: root + 'src/hooks/README.md',
        displayPath: 'src/hooks/README.md',
        content: [
          '# Custom Hooks (`src/hooks/`)',
          '',
          'Place developer-owned validation, permission, and business rules here.',
          'Under the proposed ERA Forge ownership model (`Framework/FORGE.md`), regeneration never overwrites files in `src/`.',
          '',
          'Generated hook stubs in this starter:',
          hookBlocks.length ? hookBlocks.map(function (h) { return '- `' + h + '.era`'; }).join('\n') : '- (none declared)',
          ''
        ].join('\n')
      });

      files.push({
        path: root + 'scripts/run-local.txt',
        displayPath: 'scripts/run-local.txt',
        content: cosmosHint.join('\n')
      });
    } else if (target === 'java') {
      state.entities.forEach(function (ent) {
        var entName = sanitizeIdent(ent.name, 'Entity');
        ent.actions.forEach(function (a) {
          var hookName = sanitizeIdent(a.hook, 'can' + capitalize(toSnake(a.name)));
          var fileRel = 'src/hooks/' + capitalize(hookName) + 'Hook.java';
          files.push({
            path: root + fileRel,
            displayPath: fileRel,
            content: [
              '// Planned Java target preview — not yet generated by an official Forge CLI.',
              '// Mirrors the shared forge.json model for ' + entName + '.',
              'package tech.aisdop.forge.' + sanitizeIdent(slug, 'service').toLowerCase() + '.hooks;',
              '',
              'public interface ' + capitalize(hookName) + 'Hook {',
              '    boolean check(String entityId, String actorId, long revision);',
              '}',
              ''
            ].join('\n')
          });
        });
      });

      var jEntLines = ['// Planned Java record preview (Spring Boot candidate)'];
      state.entities.forEach(function (ent) {
        var entName = sanitizeIdent(ent.name, 'Entity');
        jEntLines.push('public record ' + entName + '(');
        jEntLines.push(ent.fields.map(function (f) {
          return '    ' + javaTypeFor(f.type) + ' ' + toSnake(f.name);
        }).join(',\n'));
        jEntLines.push(') {}');
        jEntLines.push('');
      });
      files.push({
        path: root + 'src/main/java/Models.java',
        displayPath: 'src/main/java/Models.java',
        content: jEntLines.join('\n')
      });
    } else {
      state.entities.forEach(function (ent) {
        var entName = sanitizeIdent(ent.name, 'Entity');
        ent.actions.forEach(function (a) {
          var hookName = sanitizeIdent(a.hook, 'can' + capitalize(toSnake(a.name)));
          var pyHook = toSnake(hookName);
          var fileRel = 'src/hooks/' + pyHook + '.py';
          files.push({
            path: root + fileRel,
            displayPath: fileRel,
            content: [
              '# Planned Python target preview — not yet generated by an official Forge CLI.',
              '# Mirrors the shared forge.json model for ' + entName + '.',
              '',
              'def ' + pyHook + '(entity_id: str, actor_id: str, revision: int) -> bool:',
              '    """Return True if the requested action is permitted by domain rules."""',
              '    return bool(entity_id) and revision >= 0',
              ''
            ].join('\n')
          });
        });
      });

      var pLines = [
        '# Planned Python dataclass preview',
        'from dataclasses import dataclass',
        'from datetime import datetime',
        'from decimal import Decimal',
        'from uuid import UUID',
        ''
      ];
      state.entities.forEach(function (ent) {
        var entName = sanitizeIdent(ent.name, 'Entity');
        pLines.push('@dataclass(frozen=True)');
        pLines.push('class ' + entName + ':');
        ent.fields.forEach(function (f) {
          pLines.push('    ' + toSnake(f.name) + ': ' + pyTypeFor(f.type));
        });
        pLines.push('');
      });
      files.push({
        path: root + 'src/models.py',
        displayPath: 'src/models.py',
        content: pLines.join('\n')
      });
    }



    var targetNote = target === 'era'
      ? 'ERA is the first target. This archive provides a starter `forge.json`, developer-owned `src/hooks/` stubs, and `src/services/main.era` model definitions matching the current ERA toolchain.'
      : 'The `' + target + '` target is **Planned**. This archive exports your shared `forge.json` contract and illustrative `' + target + '` stub files for design review.';

    var readme = [
      '# ' + slug + ' (ERA Forge Starter)',
      '',
      (state.description || '').trim(),
      '',
      '> **Preview Notice:** Generated in your browser by the ERA Forge Starter preview.',
      '> ' + targetNote,
      '',
      '## Project Metadata',
      '',
      '- **Service:** `' + slug + '`',
      '- **Version:** `' + (state.version || '0.1.0').trim() + '`',
      '- **Target:** `' + target + (target === 'era' ? '` (primary)' : '` (planned)') + '',
      '- **Modules:** ' + (enabledModules.length ? enabledModules.map(function (id) { return '`' + id + '`'; }).join(', ') : '(none)'),
      '- **ICA draft contract:** ' + (includeIca ? forgeSpec.ica.intents.join(', ') : 'disabled'),
      '',
      '## Layout',
      '',
      '```text',
      slug + '/',
      '  forge.json       # Service specification (entities, operations, actions, hooks)',
      '  src/hooks/       # Developer-owned custom business rule stubs',
      target === 'era' ? '  src/services/    # Starter ERA type definitions & entrypoint' : '  src/             # Planned target model preview',
      includeIca ? '  generated/contracts/  # ICA draft descriptors for configured actions' : null,
      '  README.md',
      '```',
      '',
      target === 'era' ? '## Run with ERA' : null,
      target === 'era' ? '\n```sh\n' + cosmosHint.join('\n') + '```\n' : null,
      target === 'era' && useRouter ? 'Run `era run src/services/main.era` to exercise `GET /health` in process (prints `200`), or `era serve src/services/main.era --port 8080` / `docker compose up --build` to serve HTTP.\n' : null,
      '## Roadmap',
      '',
      '- **Available on `main`:** `era serve` (Option A HTTP/1.1 host), `era forge init / validate / diff / generate / check`, and Docker starter files.\n- **Planned:** Persistent database migrations, production TLS/auth integration, and Java / Python code generators.',
      '',
      '## Links',
      '',
      '- Website & Docs: https://era.aisdop.tech',
      '- GitHub organization: https://github.com/era-eco',
      ''
    ].filter(function (line) { return line !== null; }).join('\n');

    files.push({
      path: root + 'README.md',
      displayPath: 'README.md',
      content: readme
    });

    return files;
  }

  // ---- DOM helpers ----
  function el(tag, attrs, children) {
    var node = document.createElement(tag);
    if (attrs) {
      Object.keys(attrs).forEach(function (k) {
        if (k === 'className') { node.className = attrs[k]; }
        else if (k === 'textContent') { node.textContent = attrs[k]; }
        else if (k === 'checked' || k === 'disabled' || k === 'selected' || k === 'value') { node[k] = attrs[k]; }
        else if (k.indexOf('on') === 0 && typeof attrs[k] === 'function') {
          node.addEventListener(k.slice(2).toLowerCase(), attrs[k]);
        } else {
          node.setAttribute(k, attrs[k]);
        }
      });
    }
    if (children) {
      children.forEach(function (ch) {
        if (typeof ch === 'string') { node.appendChild(document.createTextNode(ch)); }
        else if (ch) { node.appendChild(ch); }
      });
    }
    return node;
  }

  // ---- Renderers ----
  var currentFiles = [];

  function renderModules() {
    var host = document.getElementById('forge-modules');
    if (!host) { return; }
    host.textContent = '';

    MODULES.forEach(function (mod) {
      var input = el('input', {
        type: 'checkbox',
        id: 'mod-' + mod.id.replace(/[^a-z0-9]/gi, '-'),
        checked: Boolean(state.modules[mod.id]),
        onChange: function (ev) {
          state.modules[mod.id] = ev.target.checked;
          updatePreview();
        }
      });

      var card = el('label', { className: 'forge-check', for: input.id }, [
        input,
        el('span', { className: 'forge-check-body' }, [
          el('span', { className: 'forge-check-top' }, [
            el('strong', { textContent: mod.label }),
            el('span', { className: 'forge-pill', textContent: mod.kind })
          ]),
          el('span', { className: 'forge-check-desc', textContent: mod.desc })
        ])
      ]);
      host.appendChild(card);
    });
  }

  function renderEntities() {
    var host = document.getElementById('forge-entities');
    if (!host) { return; }
    host.textContent = '';

    state.entities.forEach(function (ent, ei) {
      var box = el('div', { className: 'entity-card' });

      // Header row
      var nameInput = el('input', {
        type: 'text',
        className: 'forge-input entity-name-input',
        value: ent.name,
        'aria-label': 'Entity name',
        onInput: function (ev) {
          ent.name = ev.target.value;
          updatePreview();
        }
      });

      var removeEntBtn = el('button', {
        type: 'button',
        className: 'btn-mini btn-mini-danger',
        textContent: 'Remove entity',
        disabled: state.entities.length <= 1,
        onClick: function () {
          state.entities.splice(ei, 1);
          renderEntities();
          updatePreview();
        }
      });

      box.appendChild(el('div', { className: 'entity-header' }, [
        el('div', { className: 'entity-title-group' }, [
          el('span', { className: 'forge-micro-label', textContent: 'Entity' }),
          nameInput
        ]),
        removeEntBtn
      ]));

      // Operations row
      var opsWrap = el('div', { className: 'entity-ops' }, [
        el('span', { className: 'forge-micro-label', textContent: 'Operations:' })
      ]);
      ['read', 'list', 'create', 'update', 'delete'].forEach(function (op) {
        var opChk = el('input', {
          type: 'checkbox',
          checked: Boolean(ent.operations[op]),
          onChange: function (ev) {
            ent.operations[op] = ev.target.checked;
            updatePreview();
          }
        });
        opsWrap.appendChild(el('label', { className: 'op-chip' }, [opChk, ' ' + op]));
      });
      box.appendChild(opsWrap);

      // Fields table
      var tblWrap = el('div', { className: 'table-wrap entity-table-wrap' });
      var tbody = el('tbody');
      ent.fields.forEach(function (f, fi) {
        var fName = el('input', {
          type: 'text',
          className: 'forge-input forge-input-sm',
          value: f.name,
          'aria-label': 'Field name',
          onInput: function (ev) {
            f.name = ev.target.value;
            updatePreview();
          }
        });

        var fType = el('select', {
          className: 'forge-input forge-input-sm',
          'aria-label': 'Field type',
          onChange: function (ev) {
            f.type = ev.target.value;
            updatePreview();
          }
        });
        FIELD_TYPES.forEach(function (t) {
          fType.appendChild(el('option', { value: t, textContent: t, selected: f.type === t }));
        });

        var fPk = el('input', {
          type: 'checkbox',
          checked: Boolean(f.primaryKey),
          'aria-label': 'Primary key',
          onChange: function (ev) {
            f.primaryKey = ev.target.checked;
            updatePreview();
          }
        });

        var fReq = el('input', {
          type: 'checkbox',
          checked: Boolean(f.required),
          'aria-label': 'Required',
          onChange: function (ev) {
            f.required = ev.target.checked;
            updatePreview();
          }
        });

        var fDel = el('button', {
          type: 'button',
          className: 'btn-mini',
          textContent: '×',
          title: 'Remove field',
          disabled: ent.fields.length <= 1,
          onClick: function () {
            ent.fields.splice(fi, 1);
            renderEntities();
            updatePreview();
          }
        });

        tbody.appendChild(el('tr', null, [
          el('td', null, [fName]),
          el('td', null, [fType]),
          el('td', { className: 'col-center' }, [fPk]),
          el('td', { className: 'col-center' }, [fReq]),
          el('td', { className: 'col-center' }, [fDel])
        ]));
      });

      var table = el('table', { className: 'entity-table' }, [
        el('thead', null, [
          el('tr', null, [
            el('th', { textContent: 'Field' }),
            el('th', { textContent: 'Type' }),
            el('th', { textContent: 'PK', className: 'col-center' }),
            el('th', { textContent: 'Req', className: 'col-center' }),
            el('th', { textContent: '', className: 'col-center' })
          ])
        ]),
        tbody
      ]);
      tblWrap.appendChild(table);
      box.appendChild(tblWrap);

      var addFieldBtn = el('button', {
        type: 'button',
        className: 'btn-mini',
        textContent: '+ Add field',
        onClick: function () {
          ent.fields.push({ name: 'new_field_' + (ent.fields.length + 1), type: 'string', primaryKey: false, required: false });
          renderEntities();
          updatePreview();
        }
      });
      box.appendChild(el('div', { className: 'entity-sub-bar' }, [addFieldBtn]));

      // Custom actions
      var actionsBox = el('div', { className: 'entity-actions-box' });
      actionsBox.appendChild(el('div', { className: 'entity-actions-head' }, [
        el('span', { className: 'forge-micro-label', textContent: 'Custom Actions & Hooks' }),
        el('button', {
          type: 'button',
          className: 'btn-mini',
          textContent: '+ Add action',
          onClick: function () {
            var n = ent.actions.length + 1;
            ent.actions.push({
              name: 'action_' + n,
              permission: '',
              hook: 'can' + sanitizeIdent(ent.name, 'Entity') + 'Action' + n
            });
            renderEntities();
            updatePreview();
          }
        })
      ]));

      if (ent.actions.length === 0) {
        actionsBox.appendChild(el('p', { className: 'meta', textContent: 'No custom actions declared.' }));
      } else {
        ent.actions.forEach(function (a, ai) {
          actionsBox.appendChild(el('div', { className: 'action-row' }, [
            el('input', {
              type: 'text',
              className: 'forge-input forge-input-sm',
              value: a.name,
              placeholder: 'action',
              'aria-label': 'Action name',
              onInput: function (ev) { a.name = ev.target.value; updatePreview(); }
            }),
            el('input', {
              type: 'text',
              className: 'forge-input forge-input-sm',
              value: a.permission,
              placeholder: 'Auto: entity.action',
              'aria-label': 'Action permission',
              onInput: function (ev) { a.permission = ev.target.value; updatePreview(); }
            }),
            el('input', {
              type: 'text',
              className: 'forge-input forge-input-sm',
              value: a.hook,
              placeholder: 'hookName',
              'aria-label': 'Hook name',
              onInput: function (ev) { a.hook = ev.target.value; updatePreview(); }
            }),
            el('button', {
              type: 'button',
              className: 'btn-mini',
              textContent: '×',
              title: 'Remove action',
              onClick: function () {
                ent.actions.splice(ai, 1);
                renderEntities();
                updatePreview();
              }
            })
          ]));
        });
      }

      box.appendChild(actionsBox);
      host.appendChild(box);
    });
  }

  function updatePreview() {
    currentFiles = generateFiles(state);
    var slug = sanitizeSlug(state.serviceName, 'my-service');

    var zipLabel = document.getElementById('forge-download-btn');
    if (zipLabel) {
      zipLabel.textContent = 'Download ' + slug + '.zip';
    }

    var summaryEl = document.getElementById('forge-summary');
    if (summaryEl) {
      summaryEl.textContent = currentFiles.length + ' files ready · pure client-side ZIP (zero server upload)';
    }

    // Ensure active file still exists
    var active = null;
    for (var i = 0; i < currentFiles.length; i++) {
      if (currentFiles[i].displayPath === state.activeFilePath) {
        active = currentFiles[i];
        break;
      }
    }
    if (!active && currentFiles.length > 0) {
      active = currentFiles[0];
      state.activeFilePath = active.displayPath;
    }

    var treeHost = document.getElementById('forge-file-tree');
    if (treeHost) {
      treeHost.textContent = '';
      currentFiles.forEach(function (f) {
        var btn = el('button', {
          type: 'button',
          className: 'tree-file' + (f.displayPath === state.activeFilePath ? ' is-active' : ''),
          textContent: f.displayPath,
          onClick: function () {
            state.activeFilePath = f.displayPath;
            updatePreview();
          }
        });
        treeHost.appendChild(btn);
      });
    }

    var pathEl = document.getElementById('forge-preview-path');
    var codeEl = document.getElementById('forge-preview-code');
    if (pathEl && active) {
      pathEl.textContent = active.path;
    }
    if (codeEl && active) {
      codeEl.textContent = active.content;
    }
  }

  function init() {
    var root = document.getElementById('era-forge-app');
    if (!root) { return; }

    var nameInput = document.getElementById('forge-service-name');
    var versionInput = document.getElementById('forge-service-version');
    var descInput = document.getElementById('forge-service-desc');
    var targetRadios = root.querySelectorAll('input[name="forge-target"]');
    var addEntityBtn = document.getElementById('forge-add-entity');
    var downloadBtn = document.getElementById('forge-download-btn');
    var copyBtn = document.getElementById('forge-copy-file-btn');
    var statusEl = document.getElementById('forge-status');

    if (nameInput) {
      nameInput.addEventListener('input', function () {
        state.serviceName = nameInput.value;
        updatePreview();
      });
    }
    if (versionInput) {
      versionInput.addEventListener('input', function () {
        state.version = versionInput.value;
        updatePreview();
      });
    }
    if (descInput) {
      descInput.addEventListener('input', function () {
        state.description = descInput.value;
        updatePreview();
      });
    }
    for (var i = 0; i < targetRadios.length; i++) {
      targetRadios[i].addEventListener('change', function (ev) {
        if (ev.target.checked) {
          state.target = ev.target.value;
          updatePreview();
        }
      });
    }
    if (addEntityBtn) {
      addEntityBtn.addEventListener('click', function () {
        var idx = state.entities.length + 1;
        state.entities.push({
          name: 'Entity' + idx,
          operations: { read: true, list: true, create: false, update: false, delete: false },
          fields: [
            { name: 'id', type: 'string', primaryKey: true, required: true },
          ],
          actions: []
        });
        renderEntities();
        updatePreview();
      });
    }
    if (copyBtn) {
      copyBtn.addEventListener('click', function () {
        var codeEl = document.getElementById('forge-preview-code');
        var text = codeEl ? codeEl.textContent : '';
        if (navigator.clipboard && navigator.clipboard.writeText) {
          navigator.clipboard.writeText(text).then(function () {
            copyBtn.textContent = 'Copied';
            setTimeout(function () { copyBtn.textContent = 'Copy file'; }, 1400);
          });
        }
      });
    }
    if (downloadBtn) {
      downloadBtn.addEventListener('click', function () {
        var issues = validateState(state);
        if (issues.length > 0) {
          if (statusEl) {
            statusEl.textContent = 'Fix validation errors before downloading: ' + issues.join(' ');
          }
          return;
        }
        var files = generateFiles(state);
        var blob = buildZip(files);
        var slug = sanitizeSlug(state.serviceName, 'my-service');
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url;
        a.download = slug + '.zip';
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
        if (statusEl) {
          statusEl.textContent = 'Downloaded ' + slug + '.zip (' + files.length + ' files, ' + blob.size + ' bytes).';
        }
      });
    }

    renderModules();
    renderEntities();
    updatePreview();
    var initialIssues = validateState(state);
    if (statusEl && initialIssues.length > 0) {
      statusEl.textContent = 'Validation warning: ' + initialIssues.join(' ');
    }
  }

  if (typeof module !== 'undefined' && module.exports && typeof document === 'undefined') {
    module.exports = { defaultState: state, validateState: validateState, generateFiles: generateFiles, buildZip: buildZip };
  } else if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
