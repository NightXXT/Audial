// Remendo do yt-cast-receiver 2.1.0, aplicado no build (o node_modules fica intacto).
//
// Desde 15-16/12/2026 o YouTube só abre a sessão de uma tela (o /bc/bind devolve o SID e o gsessionid) quando ela tem
// um segredo: o generate_screen_id com enable_screen_id_secret_generation=true devolve {screenId, screenIdSecret}, e
// todo bind e o pedido do código de pareamento levam screenIdSecret + enforce_screen_id_secret_validation=true. É o
// que o cliente de TV do próprio YouTube faz. Sem isso o receptor falha com "Failed to establish session"
// (IncompleteAPIDataError: SID, gsessionid).
//
// O segredo fica no objeto da tela (compartilhado com o PairingCodeRequestService), nos BindParams e no contexto MDX
// salvo. Uma tela salva sem segredo (versões até a 1.0.24) não é reaproveitada: gera-se outra, e o celular precisa
// parear de novo uma vez.
//
// Cada trecho tem de aparecer exatamente uma vez: se a biblioteca mudar, o build para aqui em vez de sair quebrado.
import { readFile } from 'node:fs/promises';

const G = '__classPrivateFieldGet';
const screen = `${G}(this, _Session_screen, "f")`;
const bind = `${G}(this, _Session_bindParams, "f")`;

const patches = {
  'app/Session.js': [
    // pede o id com segredo; aceita ainda a resposta antiga (texto puro, sem segredo)
    [
      `        response = await fetch(url);
    }
    catch (error) {
        throw new ConnectionError(\`(\${${G}(this, _Session_client, "f").name}) Connection error in generating screen Id\`, url, error);
    }
    try {
        const screenId = await response.text();`,
      `        response = await fetch(\`\${url}?enable_screen_id_secret_generation=true\`);
    }
    catch (error) {
        throw new ConnectionError(\`(\${${G}(this, _Session_client, "f").name}) Connection error in generating screen Id\`, url, error);
    }
    try {
        const text = (await response.text()).trim();
        let screenId = text;
        let secret;
        if (text.startsWith('{')) {
            const data = JSON.parse(text);
            screenId = data.screenId;
            secret = data.screenIdSecret;
        }
        ${screen}.secret = secret;
        ${bind}.screenIdSecret = secret;`
    ],
    // tela salva: só reaproveita se tiver o segredo junto
    [
      `            if (storedMdxContext?.screenId) {
                ${screen}.id = storedMdxContext.screenId;`,
      `            if (storedMdxContext?.screenId && storedMdxContext.screenIdSecret) {
                ${screen}.id = storedMdxContext.screenId;
                ${screen}.secret = storedMdxContext.screenIdSecret;
                ${bind}.screenIdSecret = storedMdxContext.screenIdSecret;`
    ],
    // e guarda o segredo com o id
    [
      `        screenId: ${screen}.id
    };`,
      `        screenId: ${screen}.id,
        screenIdSecret: ${screen}.secret
    };`
    ],
    // registro do código (DIAL): o mesmo que o get_pairing_code
    [
      `            'screen_name': ${screen}.name,
            'device_id': ${bind}.id
        });
        const url = URLS.REGISTER_PAIRING_CODE;`,
      `            'screen_name': ${screen}.name,
            'device_id': ${bind}.id
        });
        if (${screen}.secret) {
            params.set('screenId', ${screen}.id);
            params.set('screenIdSecret', ${screen}.secret);
            params.set('enforce_screen_id_secret_validation', 'true');
        }
        const url = URLS.REGISTER_PAIRING_CODE;`
    ]
  ],
  'app/BindParams.js': [
    // todo bind (início da sessão, RPC e envio de mensagens) leva o segredo
    [
      `            zx: ${G}(this, _BindParams_instances, "m", _BindParams_generateZX).call(this),
            t: this.t
        };`,
      `            zx: ${G}(this, _BindParams_instances, "m", _BindParams_generateZX).call(this),
            t: this.t,
            screenIdSecret: this.screenIdSecret,
            enforce_screen_id_secret_validation: this.screenIdSecret ? 'true' : undefined
        };`
    ]
  ],
  'app/PairingCodeRequestService.js': [
    [
      `        'device_id': ${G}(this, _PairingCodeRequestService_bindParams, "f").id
    });
    const url = URLS.GET_PAIRING_CODE;`,
      `        'device_id': ${G}(this, _PairingCodeRequestService_bindParams, "f").id
    });
    if (${G}(this, _PairingCodeRequestService_screen, "f").secret) {
        params.set('screenId', ${G}(this, _PairingCodeRequestService_screen, "f").id);
        params.set('screenIdSecret', ${G}(this, _PairingCodeRequestService_screen, "f").secret);
        params.set('enforce_screen_id_secret_validation', 'true');
    }
    const url = URLS.GET_PAIRING_CODE;`
    ]
  ]
};

export const screenSecretPatch = {
  name: 'audial-screen-id-secret',
  setup(b) {
    const applied = new Set();
    b.onLoad({ filter: /yt-cast-receiver[\\/]dist[\\/]lib[\\/]app[\\/](Session|BindParams|PairingCodeRequestService)\.js$/ }, async (args) => {
      const key = 'app/' + args.path.split(/[\\/]/).pop();
      let text = (await readFile(args.path, 'utf8')).replace(/\r\n/g, '\n');
      for (const [from, to] of patches[key]) {
        const count = text.split(from).length - 1;
        if (count !== 1) {
          throw new Error(`screen-secret-patch: trecho de ${key} encontrado ${count} vezes (a biblioteca mudou?)`);
        }
        text = text.replace(from, () => to);
      }
      applied.add(key);
      return { contents: text, loader: 'js' };
    });
    b.onEnd((result) => {
      if (result.errors.length === 0 && applied.size !== Object.keys(patches).length) {
        throw new Error('screen-secret-patch: nem todos os arquivos do yt-cast-receiver foram remendados');
      }
    });
  }
};
