import { bindings, defineConfig, defineWorker, exports } from "cf/config";
import * as entrypoint from "./src/index.ts" with { type: "cf-worker" };

const matchmakerWorkerRef = defineWorker({
  name: "modthemew-matchmaker",
  entrypoint,
  compatibilityDate: "2026-12-27",
  exports: {
    MatchmakerQueueDO: exports.durableObject({ storage: "sqlite" }),
    GameRoomDO: exports.durableObject({ storage: "sqlite" }),
  },
});

export default defineConfig({
  worker: {
    name: "modthemew-matchmaker",
    entrypoint,
    compatibilityDate: "2026-12-27",
    compatibilityFlags: ["nodejs_compat"],
    domains: ["mp.mewvoice.com"],
    env: {
      MATCHMAKER_QUEUE: bindings.durableObject({
        worker: matchmakerWorkerRef,
        exportName: "MatchmakerQueueDO",
      }),
      GAME_ROOMS: bindings.durableObject({
        worker: matchmakerWorkerRef,
        exportName: "GameRoomDO",
      }),
    },
    exports: {
      MatchmakerQueueDO: exports.durableObject({ storage: "sqlite" }),
      GameRoomDO: exports.durableObject({ storage: "sqlite" }),
    },
    observability: {
      enabled: true,
      logs: {
        enabled: true,
        headSamplingRate: 1,
      },
      traces: {
        enabled: true,
        headSamplingRate: 0.05,
      },
    },
  },
});
