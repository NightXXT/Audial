// Substitui o DialServer do yt-cast-receiver no bundle (veja build.mjs). O Audial não anuncia o receptor na rede local
// (SSDP/DIAL): o pareamento é só pelo código da TV, que passa pelos servidores do Google. Assim o node.exe não abre
// nenhuma porta e o express/body-parser/peer-dial nem entram no main.mjs.
// os mesmos valores de STATUSES em yt-cast-receiver/dist/lib/Constants.js
const STATUSES = { STOPPED: 'stopped', RUNNING: 'running' };

export default class DialServer {
  status = STATUSES.STOPPED;

  constructor() {}

  async start() {
    this.status = STATUSES.RUNNING;
  }

  async stop() {
    this.status = STATUSES.STOPPED;
  }
}
