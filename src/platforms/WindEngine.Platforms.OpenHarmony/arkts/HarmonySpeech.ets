import { textToSpeech } from '@kit.CoreSpeechKit';
import { deviceInfo } from '@kit.BasicServicesKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import type { WindNativeSession, WindSpeechAdapter } from './WindSession';

interface InstalledVoice {
  id: string;
  name: string;
  language: string;
  person: number;
  style: string;
}

interface SpeechRequest {
  owner: number;
  request: string;
  text: string;
  language: string;
  voiceId: string;
  volume: number;
  rate: number;
  generation: number;
}

// 所有方法均由 Ability 或 N-API thread-safe function 在 ArkTS 宿主线程执行。
export class HarmonySpeech implements WindSpeechAdapter {
  private readonly native: WindNativeSession;
  constructor(native: WindNativeSession) { this.native = native; }
  private attached: boolean = false;
  private foreground: boolean = false;
  private lifecycle: number = 0;
  private generation: number = 0;
  private owner: number = 0;
  private voices: InstalledVoice[] = [];
  private engine: textToSpeech.TextToSpeechEngine | undefined = undefined;
  private engineVoice: string = '';
  private active: SpeechRequest | undefined = undefined;
  private pending: SpeechRequest | undefined = undefined;
  private pumping: boolean = false;

  attach(): void {
    this.attached = true;
    const lifecycle = ++this.lifecycle;
    this.loadVoices(lifecycle);
  }

  detach(): void {
    this.attached = false;
    this.foreground = false;
    this.lifecycle++;
    this.generation++;
    this.pending = undefined;
    this.stopCurrent();
    this.releaseEngine();
    this.voices = [];
    this.native.speechVoices('[]');
  }

  setForeground(active: boolean): void {
    this.foreground = active;
    if (!active) { this.suspend(); }
  }

  private suspend(): void {
    this.generation++;
    this.pending = undefined;
    this.stopCurrent();
  }

  private async loadVoices(lifecycle: number): Promise<void> {
    let probe: textToSpeech.TextToSpeechEngine | undefined = undefined;
    const installed: InstalledVoice[] = [];
    try {
      if (!canIUse('SystemCapability.AI.TextToSpeech')) {
        return;
      }
      const query: textToSpeech.VoiceQuery = { requestId: `windCatalog${lifecycle}`, online: 1 };
      let catalog: textToSpeech.VoiceInfo[];
      if (deviceInfo.sdkApiVersion >= 19) {
        catalog = await textToSpeech.listVoices(query);
      } else {
        // API 13–18 只能通过引擎查询目录，优先尝试系统自带中文，再尝试已装英语。
        try {
          probe = await this.createEngine({ id: '', name: '', language: 'zh-CN', person: 0, style: 'interaction-broadcast' });
        } catch (_) {
          probe = await this.createEngine({ id: '', name: '', language: 'en-US', person: 8, style: 'interaction-broadcast' });
        }
        catalog = await probe.listVoices(query);
        probe.shutdown();
        probe = undefined;
      }
      for (const info of catalog) {
        if (!this.attached || lifecycle !== this.lifecycle) {
          return;
        }
        if (info.status !== undefined && info.status !== 'INSTALLED') {
          continue;
        }
        const language = info.language.replace(/_/g, '-');
        const style = info.style || 'interaction-broadcast';
        const id = `${language}:${info.person}:${style}`;
        if (installed.some((voice: InstalledVoice) => voice.id === id)) {
          continue;
        }
        const voice: InstalledVoice = { id: id, name: info.description || id,
          language: language, person: info.person, style: style };
        if (info.status === undefined) {
          // 旧系统未报告下载状态，只收录能创建离线引擎的音色，不调用下载接口。
          try {
            probe = await this.createEngine(voice);
            probe.shutdown();
            probe = undefined;
          } catch (_) {
            continue;
          }
        }
        installed.push(voice);
      }
    } catch (_) {
      hilog.warn(0, 'WindEngine', 'Offline accessibility speech catalog unavailable.');
    } finally {
      if (probe !== undefined) {
        try { probe.shutdown(); } catch (_) { }
      }
      if (this.attached && lifecycle === this.lifecycle) {
        this.voices = installed;
        this.native.speechVoices(JSON.stringify(installed));
        hilog.info(0, 'WindEngine', 'Offline accessibility speech catalog: %{public}d installed voices.', installed.length);
      }
    }
  }

  private createEngine(voice: InstalledVoice): Promise<textToSpeech.TextToSpeechEngine> {
    return new Promise<textToSpeech.TextToSpeechEngine>((resolve, reject) => {
      let expired = false;
      const timer = setTimeout(() => {
        expired = true;
        reject(new Error('Speech engine initialization timed out.'));
      }, 15000);
      try {
        textToSpeech.createEngine({ language: voice.language, person: voice.person, online: 1,
          extraParams: { style: voice.style, isBackStage: false } }).then((engine: textToSpeech.TextToSpeechEngine) => {
          clearTimeout(timer);
          if (expired) {
            try { engine.shutdown(); } catch (_) { }
          } else {
            resolve(engine);
          }
        }).catch(() => {
          clearTimeout(timer);
          reject(new Error('Offline speech engine unavailable.'));
        });
      } catch (_) {
        clearTimeout(timer);
        reject(new Error('Offline speech engine unavailable.'));
      }
    });
  }

  dispatch(owner: number, command: number, request: string, text: string,
    language: string, voiceId: string, volume: number, rate: number): void {
    if (!this.attached) { return; }
    if (command !== 1) {
      if (owner !== this.owner) { return; }
      this.suspend();
      if (command === 3) { this.releaseEngine(); }
      return;
    }
    if (!this.foreground) {
      this.native.speechCompleted(owner, request, 1);
      return;
    }
    this.owner = owner;
    this.stopCurrent();
    this.pending = { owner: owner, request: request, text: text, language: language, voiceId: voiceId,
      volume: volume, rate: rate, generation: ++this.generation };
    this.pump();
  }

  private async pump(): Promise<void> {
    if (this.pumping) { return; }
    this.pumping = true;
    try {
      while (this.attached && this.pending !== undefined) {
        const request = this.pending;
        this.pending = undefined;
        const language = request.language.toLowerCase().replace(/_/g, '-');
        const voice = this.voices.find((item: InstalledVoice) => item.id === request.voiceId)
          ?? this.voices.find((item: InstalledVoice) => item.language.toLowerCase() === language)
          ?? this.voices.find((item: InstalledVoice) => item.language.split('-')[0].toLowerCase() === language.split('-')[0]);
        if (voice === undefined) {
          this.native.speechCompleted(request.owner, request.request, 0);
          continue;
        }
        try {
          if (this.engineVoice !== voice.id || this.engine === undefined) {
            this.releaseEngine();
            const engine = await this.createEngine(voice);
            if (!this.attached || request.generation !== this.generation) {
              engine.shutdown();
              continue;
            }
            this.engine = engine;
            this.engineVoice = voice.id;
            engine.setListener({
              onStart: (_id: string, _response: textToSpeech.StartResponse): void => { },
              onComplete: (id: string, response: textToSpeech.CompleteResponse): void => {
                // 合成完成仍可能正在播放，必须等播放完成才推进托管队列。
                if (response.type === 1) { this.complete(engine, id, true); }
              },
              onStop: (id: string, _response: textToSpeech.StopResponse): void => { this.complete(engine, id, true); },
              onError: (id: string, code: number, _message: string): void => {
                hilog.warn(0, 'WindEngine', 'Accessibility speech engine error: %{public}d', code);
                this.complete(engine, id, false);
              }
            });
          }
          this.active = request;
          // 系统支持播报标记；全角化 XML 分隔符，避免把玩家文字解释成控制标记。
          const plain = request.text.replace(/&/g, '＆').replace(/</g, '＜').replace(/>/g, '＞');
          this.engine.speak(plain, { requestId: this.requestId(request), extraParams: {
            speed: Math.pow(2, Math.max(-10, Math.min(10, request.rate)) / 10),
            volume: Math.max(0, Math.min(100, request.volume)) / 100, playType: 1, queueMode: 0
          } });
        } catch (_) {
          if (request.generation === this.generation && this.attached) {
            this.active = undefined;
            this.releaseEngine();
            this.native.speechCompleted(request.owner, request.request, 0);
          }
        }
      }
    } finally {
      this.pumping = false;
    }
  }

  private requestId(request: SpeechRequest): string { return `wind${request.owner}r${request.request}`; }

  private complete(engine: textToSpeech.TextToSpeechEngine, requestId: string, success: boolean): void {
    const active = this.active;
    if (engine !== this.engine || active === undefined || this.requestId(active) !== requestId) { return; }
    this.active = undefined;
    this.native.speechCompleted(active.owner, active.request, success ? 1 : 0);
  }

  private stopCurrent(): void {
    this.active = undefined;
    try { this.engine?.stop(); } catch (_) { }
  }

  private releaseEngine(): void {
    const engine = this.engine;
    this.engine = undefined;
    this.engineVoice = '';
    try { engine?.shutdown(); } catch (_) { }
  }
}
