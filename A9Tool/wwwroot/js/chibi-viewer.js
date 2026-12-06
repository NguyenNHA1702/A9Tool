// PRTS Smart LRU Cache Engine for Spine 2D Chibi Assets
window.ChibiCache = {
    CACHE_NAME: "prts-chibi-cache-v1",
    MAX_SIZE_BYTES: 50 * 1024 * 1024, // 50 MB Quota
    META_KEY: "prts_chibi_cache_meta",

    getMeta: function () {
        try {
            return JSON.parse(localStorage.getItem(this.META_KEY) || "{}");
        } catch (e) {
            return {};
        }
    },

    saveMeta: function (meta) {
        try {
            localStorage.setItem(this.META_KEY, JSON.stringify(meta));
        } catch (e) { }
    },

    getSizeMB: function () {
        const meta = this.getMeta();
        let totalBytes = 0;
        for (let key in meta) {
            totalBytes += meta[key].size || 0;
        }
        return (totalBytes / (1024 * 1024)).toFixed(1);
    },

    fetchCached: async function (url) {
        const cleanUrl = url ? url.replace(/#/g, "%23") : "";
        if (!cleanUrl) throw new Error("Empty URL");

        // 1. Try CacheStorage first (0ms Instant SSD Read)
        try {
            if ("caches" in window) {
                const cache = await caches.open(this.CACHE_NAME);
                const matched = await cache.match(cleanUrl);
                if (matched) {
                    const meta = this.getMeta();
                    if (meta[cleanUrl]) {
                        meta[cleanUrl].lastAccess = Date.now();
                        this.saveMeta(meta);
                    }
                    console.log("[ChibiCache] HIT (0ms):", cleanUrl);
                    return matched;
                }
            }
        } catch (e) {
            console.warn("[ChibiCache] Match error:", e);
        }

        // 2. Network Fetch if Cache Miss
        console.log("[ChibiCache] MISS (Downloading):", cleanUrl);
        const res = await fetch(cleanUrl, { mode: "cors" });
        if (!res.ok) {
            throw new Error(`HTTP ${res.status} fetching ${cleanUrl}`);
        }

        const resClone = res.clone();
        const blob = await res.blob();
        const size = blob.size;

        // 3. Smart LRU Eviction & Save to Cache
        try {
            if ("caches" in window) {
                await this.evictIfOverQuota(size);
                const cache = await caches.open(this.CACHE_NAME);
                await cache.put(cleanUrl, resClone);

                const meta = this.getMeta();
                meta[cleanUrl] = {
                    size: size,
                    lastAccess: Date.now()
                };
                this.saveMeta(meta);
            }
        } catch (e) {
            console.warn("[ChibiCache] Save error:", e);
        }

        return new Response(blob, {
            headers: res.headers,
            status: res.status,
            statusText: res.statusText
        });
    },

    evictIfOverQuota: async function (newBytes) {
        try {
            const meta = this.getMeta();
            let totalBytes = 0;
            const entries = [];
            for (let url in meta) {
                totalBytes += meta[url].size || 0;
                entries.push({ url, size: meta[url].size || 0, lastAccess: meta[url].lastAccess || 0 });
            }

            if (totalBytes + newBytes > this.MAX_SIZE_BYTES) {
                console.log("[ChibiCache] Cache limit (50MB) reached! Running LRU auto-pruning...");
                // Sort ascending by lastAccess: oldest accessed files get pruned first
                entries.sort((a, b) => a.lastAccess - b.lastAccess);
                const cache = await caches.open(this.CACHE_NAME);
                const targetBytes = this.MAX_SIZE_BYTES * 0.8; // Prune down to 40MB

                for (const item of entries) {
                    if (totalBytes + newBytes <= targetBytes) break;
                    await cache.delete(item.url);
                    totalBytes -= item.size;
                    delete meta[item.url];
                }
                this.saveMeta(meta);
            }
        } catch (e) {
            console.warn("[ChibiCache] Eviction error:", e);
        }
    },

    clearAll: async function () {
        try {
            if ("caches" in window) {
                await caches.delete(this.CACHE_NAME);
            }
            localStorage.removeItem(this.META_KEY);
            console.log("[ChibiCache] Cache cleared successfully.");
            return true;
        } catch (e) {
            console.error("[ChibiCache] Clear error:", e);
            return false;
        }
    }
};

window.ChibiViewer = {
    playerInstance: null,
    currentIdleAnim: "Relax",
    dotNetRef: null,

    init: function (containerId, skelUrl, atlasUrl, dotNetRef) {
        this.dotNetRef = dotNetRef || null;

        if (this.playerInstance) {
            try { this.playerInstance.dispose(); } catch (e) { }
            this.playerInstance = null;
        }

        const container = document.getElementById(containerId);
        if (!container) {
            console.error("[ChibiViewer] Container not found:", containerId);
            return;
        }
        container.innerHTML = "";

        // Encode any stray '#' characters in URLs to prevent browser hashtag fragmentation
        skelUrl = skelUrl ? skelUrl.replace(/#/g, "%23") : "";
        atlasUrl = atlasUrl ? atlasUrl.replace(/#/g, "%23") : "";

        console.log("[ChibiViewer] Initializing Spine Player:", { skelUrl, atlasUrl });

        const self = this;
        try {
            this.playerInstance = new spine.SpinePlayer(containerId, {
                skelUrl: skelUrl,
                atlasUrl: atlasUrl,
                showControls: false,
                alpha: true,
                backgroundColor: "#00000000",
                viewport: {
                    x: -250,
                    y: -50,
                    width: 500,
                    height: 500,
                    padLeft: "5%",
                    padRight: "5%"
                },
                success: function (player) {
                    console.log("[ChibiViewer] Spine loaded successfully!");
                    if (player && player.skeleton && player.skeleton.data && player.skeleton.data.animations) {
                        const anims = player.skeleton.data.animations.map(a => a.name);
                        console.log("[ChibiViewer] Available animations:", anims);
                        let idleCandidate = anims.find(a => a.toLowerCase() === "idle" || a.toLowerCase() === "relax") || anims[0];
                        if (idleCandidate) {
                            self.currentIdleAnim = idleCandidate;
                            try {
                                player.animationState.setAnimation(0, idleCandidate, true);
                            } catch (e) { }
                        }

                        // Send available animations list back to Blazor for dynamic action buttons
                        if (self.dotNetRef) {
                            try {
                                const sizeMB = window.ChibiCache ? window.ChibiCache.getSizeMB() : "0.0";
                                self.dotNetRef.invokeMethodAsync("OnAnimationsLoaded", anims, sizeMB);
                            } catch (e) {
                                console.error("[ChibiViewer] Error invoking OnAnimationsLoaded:", e);
                            }
                        }
                    }
                },
                error: function (player, msg) {
                    console.error("[ChibiViewer] Failed to load Spine model:", msg);
                    container.innerHTML = `<div style="color: #ef4444; font-family: 'JetBrains Mono', monospace; font-size: 13px; padding: 28px; text-align: center; border: 1px dashed rgba(239, 68, 68, 0.4); background: rgba(239, 68, 68, 0.06); margin: 30px auto; max-width: 480px;">
                        <div style="font-weight: 800; letter-spacing: 1.5px; margin-bottom: 8px;">[PRTS WARN // MODEL ASSET UNAVAILABLE]</div>
                        <div style="color: #94a3b8; font-size: 11px; line-height: 1.5;">${msg || 'Live Spine 3.8 chibi data is not yet indexed for this specific mode/outfit.'}</div>
                        <div style="color: #f59e0b; font-size: 11px; margin-top: 10px; cursor: pointer; text-decoration: underline;" onclick="document.getElementById('chibi-btn-fallback-dorm')?.click()">Click here to try DORMITORY mode instead</div>
                    </div>`;

                    if (self.dotNetRef) {
                        try {
                            const sizeMB = window.ChibiCache ? window.ChibiCache.getSizeMB() : "0.0";
                            self.dotNetRef.invokeMethodAsync("OnAnimationsLoaded", [], sizeMB);
                        } catch (e) { }
                    }
                }
            });
        } catch (err) {
            console.error("[ChibiViewer] Exception during init:", err);
        }
    },

    setAnimation: function (animName, loop) {
        if (!this.playerInstance || !this.playerInstance.animationState) {
            console.warn("[ChibiViewer] Player or animationState not ready.");
            return;
        }

        try {
            const allAnims = this.playerInstance.skeleton.data.animations || [];
            let matched = allAnims.find(a => a.name.toLowerCase() === animName.toLowerCase());

            if (!matched) {
                if (animName.toLowerCase() === "idle" || animName.toLowerCase() === "relax") {
                    matched = allAnims.find(a => a.name.toLowerCase() === "idle" || a.name.toLowerCase() === "relax");
                }
            }

            if (!matched) {
                console.warn("[ChibiViewer] Animation not found on model:", animName);
                return;
            }

            const targetAnim = matched.name;
            this.playerInstance.animationState.setAnimation(0, targetAnim, loop);
            if (!loop) {
                const idle = this.currentIdleAnim || "Idle";
                this.playerInstance.animationState.addAnimation(0, idle, true, 0);
            }
        } catch (e) {
            console.error("[ChibiViewer] Error setting animation:", e);
        }
    },

    getCacheSizeMB: function () {
        return window.ChibiCache ? window.ChibiCache.getSizeMB() : "0.0";
    },

    clearCache: async function () {
        if (window.ChibiCache) {
            await window.ChibiCache.clearAll();
        }
        return "0.0";
    },

    dispose: function () {
        if (this.playerInstance) {
            try {
                this.playerInstance.dispose();
            } catch (e) {
                console.error("[ChibiViewer] Error disposing player:", e);
            }
            this.playerInstance = null;
        }
        this.dotNetRef = null;
    }
};
