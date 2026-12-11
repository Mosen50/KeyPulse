// KeyPulse Web Audio micro-sound synthesizer
// Pure procedural audio: zero external assets, ultra-low latency, gentle & non-fatiguing.

class SoundEngine {
  constructor() {
    this.ctx = null;
    this.enabled = true;
    this.volume = 0.35;
    this.style = 'soft'; // 'soft' | 'glass' | 'mechanical'
  }

  configure({ soundEnabled, soundVolume, soundStyle }) {
    if (typeof soundEnabled === 'boolean') this.enabled = soundEnabled;
    if (typeof soundVolume === 'number') this.volume = Math.max(0, Math.min(1, soundVolume));
    if (typeof soundStyle === 'string') this.style = soundStyle;
    if ((!this.enabled || this.volume <= 0.001) && this.ctx && this.ctx.state === 'running') {
      this.ctx.suspend().catch(() => {});
    }
  }

  ensureContext() {
    if (!this.enabled || this.volume <= 0.001) return null;
    if (!this.ctx) {
      const AudioCtx = window.AudioContext || window.webkitAudioContext;
      if (!AudioCtx) return null;
      this.ctx = new AudioCtx();
    }
    if (this.ctx.state !== 'running') {
      if (this.ctx.state === 'suspended') {
        this.ctx.resume().catch(() => {});
      }
      return null;
    }
    return this.ctx;
  }

  playShortcut(action = 'default') {
    const ctx = this.ensureContext();
    if (!ctx) return;

    const now = ctx.currentTime;
    const gainScale = this.volume * 0.28;

    if (this.style === 'mechanical') {
      this._playMechanicalTap(ctx, now, gainScale);
    } else if (this.style === 'glass') {
      this._playGlassTap(ctx, now, gainScale, action === 'undo' ? 660 : 784);
    } else {
      this._playSoftTap(ctx, now, gainScale, action === 'undo' ? 392 : 466);
    }
  }

  playCopyConfirmed() {
    const ctx = this.ensureContext();
    if (!ctx) return;

    const now = ctx.currentTime;
    const gainScale = this.volume * 0.26;

    if (this.style === 'mechanical') {
      // Crisp double-step confirmation harmonic over a tactile click
      this._playTone(ctx, now, 587.33, 0.07, gainScale * 0.55, 'triangle');
      this._playTone(ctx, now + 0.048, 880.0, 0.14, gainScale * 0.65, 'sine');
    } else if (this.style === 'glass') {
      // Crystalline ascending fifth
      this._playTone(ctx, now, 783.99, 0.11, gainScale * 0.5, 'sine');
      this._playTone(ctx, now + 0.055, 1174.66, 0.22, gainScale * 0.6, 'sine');
    } else {
      // Warm silky two-note chime (E5 -> B5)
      this._playTone(ctx, now, 659.25, 0.11, gainScale * 0.52, 'sine');
      this._playTone(ctx, now + 0.055, 987.77, 0.21, gainScale * 0.62, 'sine');
    }
  }

  playCopyUnchanged() {
    const ctx = this.ensureContext();
    if (!ctx) return;

    const now = ctx.currentTime;
    const gainScale = this.volume * 0.14;
    // Very subtle muted downward soft thud so user notices without being startled
    this._playTone(ctx, now, 280, 0.08, gainScale, 'sine', 220);
  }

  _playSoftTap(ctx, now, gainScale, freq) {
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = 'sine';
    osc.frequency.setValueAtTime(freq, now);
    osc.frequency.exponentialRampToValueAtTime(freq * 1.18, now + 0.045);

    gain.gain.setValueAtTime(0.0001, now);
    gain.gain.linearRampToValueAtTime(gainScale * 0.65, now + 0.006);
    gain.gain.exponentialRampToValueAtTime(0.0001, now + 0.068);

    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start(now);
    osc.stop(now + 0.075);
  }

  _playGlassTap(ctx, now, gainScale, freq) {
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = 'triangle';
    osc.frequency.setValueAtTime(freq, now);
    osc.frequency.exponentialRampToValueAtTime(freq * 1.05, now + 0.04);

    gain.gain.setValueAtTime(0.0001, now);
    gain.gain.linearRampToValueAtTime(gainScale * 0.45, now + 0.004);
    gain.gain.exponentialRampToValueAtTime(0.0001, now + 0.075);

    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start(now);
    osc.stop(now + 0.08);
  }

  _playMechanicalTap(ctx, now, gainScale) {
    // Low warm thock body
    const osc = ctx.createOscillator();
    const oscGain = ctx.createGain();
    osc.type = 'triangle';
    osc.frequency.setValueAtTime(210, now);
    osc.frequency.exponentialRampToValueAtTime(95, now + 0.032);

    oscGain.gain.setValueAtTime(0.0001, now);
    oscGain.gain.linearRampToValueAtTime(gainScale * 0.9, now + 0.003);
    oscGain.gain.exponentialRampToValueAtTime(0.0001, now + 0.04);

    osc.connect(oscGain);
    oscGain.connect(ctx.destination);
    osc.start(now);
    osc.stop(now + 0.045);

    // Subtle crisp switch click (short bandpass noise burst)
    const bufferSize = Math.floor(ctx.sampleRate * 0.014);
    const buffer = ctx.createBuffer(1, bufferSize, ctx.sampleRate);
    const data = buffer.getChannelData(0);
    for (let i = 0; i < bufferSize; i++) {
      data[i] = (Math.random() * 2 - 1) * Math.exp(-i / (bufferSize * 0.3));
    }

    const noise = ctx.createBufferSource();
    noise.buffer = buffer;

    const filter = ctx.createBiquadFilter();
    filter.type = 'bandpass';
    filter.frequency.setValueAtTime(2600, now);
    filter.Q.setValueAtTime(2.2, now);

    const nGain = ctx.createGain();
    nGain.gain.setValueAtTime(gainScale * 0.55, now);
    nGain.gain.exponentialRampToValueAtTime(0.0001, now + 0.014);

    noise.connect(filter);
    filter.connect(nGain);
    nGain.connect(ctx.destination);
    noise.start(now);
  }

  _playTone(ctx, startTime, freq, duration, peakGain, type = 'sine', endFreq = null) {
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = type;
    osc.frequency.setValueAtTime(freq, startTime);
    if (endFreq !== null) {
      osc.frequency.exponentialRampToValueAtTime(endFreq, startTime + duration);
    }

    gain.gain.setValueAtTime(0.0001, startTime);
    gain.gain.linearRampToValueAtTime(peakGain, startTime + 0.008);
    gain.gain.exponentialRampToValueAtTime(0.0001, startTime + duration);

    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start(startTime);
    osc.stop(startTime + duration + 0.015);
  }
}

window.KeyPulseSound = new SoundEngine();
