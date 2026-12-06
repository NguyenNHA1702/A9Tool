/**
 * PRTS Voice Line Player Engine
 * Handles audio streaming, playback tracking, fallback resolution, and UI sync.
 */
window.prtsVoicePlayer = {
    audio: null,
    currentVoiceId: null,
    currentFallbackUrl: null,
    dotNetHelper: null,
    isFallbackTried: false,

    init: function (dotNetRef) {
        this.dotNetHelper = dotNetRef;
        if (!this.audio) {
            this.audio = new Audio();
            this.audio.preload = "auto";

            this.audio.addEventListener("timeupdate", () => {
                if (this.dotNetHelper && this.audio && !isNaN(this.audio.duration)) {
                    this.dotNetHelper.invokeMethodAsync("OnVoiceProgress", this.audio.currentTime, this.audio.duration);
                }
            });

            this.audio.addEventListener("playing", () => {
                if (this.dotNetHelper && this.currentVoiceId) {
                    this.dotNetHelper.invokeMethodAsync("OnVoicePlayStateChanged", this.currentVoiceId, true);
                }
            });

            this.audio.addEventListener("pause", () => {
                if (this.dotNetHelper && this.currentVoiceId) {
                    this.dotNetHelper.invokeMethodAsync("OnVoicePlayStateChanged", this.currentVoiceId, false);
                }
            });

            this.audio.addEventListener("ended", () => {
                const finishedId = this.currentVoiceId;
                this.currentVoiceId = null;
                if (this.dotNetHelper) {
                    this.dotNetHelper.invokeMethodAsync("OnVoiceEnded", finishedId);
                }
            });

            this.audio.addEventListener("error", (e) => {
                console.warn("[PRTS Voice] Audio playback failed:", this.audio.src, e);
                // If primary failed and fallback exists, try fallback once
                if (!this.isFallbackTried && this.currentFallbackUrl && this.audio.src !== this.currentFallbackUrl) {
                    console.info("[PRTS Voice] Retrying with fallback source:", this.currentFallbackUrl);
                    this.isFallbackTried = true;
                    this.audio.src = this.currentFallbackUrl;
                    this.audio.load();
                    this.audio.play().catch(err => {
                        console.warn("[PRTS Voice] Fallback also failed:", err);
                        this.notifyError();
                    });
                    return;
                }
                this.notifyError();
            });
        }
    },

    notifyError: function () {
        const failedId = this.currentVoiceId;
        this.currentVoiceId = null;
        if (this.dotNetHelper && failedId) {
            this.dotNetHelper.invokeMethodAsync("OnVoiceError", failedId);
        }
    },

    play: function (voiceId, primaryUrl, fallbackUrl) {
        if (!this.audio) return;

        // If toggling same voice line
        if (this.currentVoiceId === voiceId) {
            if (!this.audio.paused) {
                this.audio.pause();
            } else {
                this.audio.play().catch(e => console.warn("[PRTS Voice] Resume error:", e));
            }
            return;
        }

        // New voice line selected
        this.currentVoiceId = voiceId;
        this.currentFallbackUrl = fallbackUrl || null;
        this.isFallbackTried = false;

        this.audio.pause();
        this.audio.currentTime = 0;
        this.audio.src = primaryUrl;
        this.audio.load();

        this.audio.play().catch(err => {
            console.warn("[PRTS Voice] Direct play error (waiting or blocked):", err);
        });
    },

    pause: function () {
        if (this.audio && !this.audio.paused) {
            this.audio.pause();
        }
    },

    stop: function () {
        if (this.audio) {
            this.audio.pause();
            this.audio.currentTime = 0;
            const stoppedId = this.currentVoiceId;
            this.currentVoiceId = null;
            if (this.dotNetHelper && stoppedId) {
                this.dotNetHelper.invokeMethodAsync("OnVoicePlayStateChanged", stoppedId, false);
            }
        }
    },

    seek: function (seconds) {
        if (this.audio && !isNaN(this.audio.duration)) {
            this.audio.currentTime = Math.max(0, Math.min(seconds, this.audio.duration));
        }
    },

    dispose: function () {
        this.stop();
        this.dotNetHelper = null;
    }
};
