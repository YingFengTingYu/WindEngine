import { display } from '@kit.ArkUI';
import { sensor } from '@kit.SensorServiceKit';

export class WindGravity {
    private subscription: sensor.SensorId | undefined;
    private rotation: number = 0;
    private readonly publish: (x: number, y: number, z: number, timestamp: number, turns: number, fused: number) => void;

    constructor(publish: (x: number, y: number, z: number, timestamp: number, turns: number, fused: number) => void) {
        this.publish = publish;
    }

    private readonly displayChanged = (_id: number): void => {
        try {
            this.rotation = display.getDefaultDisplaySync().rotation;
        } catch {
            this.rotation = 0;
        }
    };

    private readonly sample = (event: sensor.GravityResponse): void => {
        if (this.subscription === undefined) return;
        this.publish(event.x, event.y, event.z, event.timestamp, this.rotation,
            this.subscription === sensor.SensorId.GRAVITY ? 1 : 0);
    };

    setActive(active: boolean): void {
        if (active === (this.subscription !== undefined)) return;
        if (!active) {
            const subscription = this.subscription;
            this.subscription = undefined;
            try {
                if (subscription === sensor.SensorId.GRAVITY) sensor.off(sensor.SensorId.GRAVITY, this.sample);
                else sensor.off(sensor.SensorId.ACCELEROMETER, this.sample);
            } catch {
                // The service may already have stopped reporting in the background.
            }
            try {
                display.off('change', this.displayChanged);
            } catch {
                // Display service is optional on this target.
            } finally {
                this.publish(0, 0, 0, 0, -1, 0);
            }
            return;
        }

        try {
            sensor.on(sensor.SensorId.GRAVITY, this.sample, { interval: 20000000 });
            this.subscription = sensor.SensorId.GRAVITY;
        } catch {
            try {
                sensor.on(sensor.SensorId.ACCELEROMETER, this.sample, { interval: 20000000 });
                this.subscription = sensor.SensorId.ACCELEROMETER;
            } catch {
                return;
            }
        }
        this.displayChanged(0);
        try {
            display.on('change', this.displayChanged);
        } catch {
            // Keep the last known orientation if display notifications are unavailable.
        }
    }
}
