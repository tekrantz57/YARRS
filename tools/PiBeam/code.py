"""YARRS bench reader for SB Components PiBeam running CircuitPython."""
import time
import board
import digitalio
import supervisor

# CircuitPython's terminal title contains non-ASCII bytes. Keep it off the
# protocol stream and start each connection with a fresh line.
if hasattr(supervisor, "status_bar"):
    supervisor.status_bar.console = False

# BT1, BT2, BT3. Keep GP20 as an input and leave the SD bus alone.
buttons = []
for pin in (board.GP7, board.GP28, board.GP20):
    button = digitalio.DigitalInOut(pin)
    button.switch_to_input(pull=digitalio.Pull.UP)
    buttons.append(button)

uids = ("BEEF0001", "BEEF0002", "BEEF0003")
led = digitalio.DigitalInOut(board.GP25)
led.switch_to_output(value=False)
connected = False
armed = False
last_status = 0
candidate = stable = tuple(button.value for button in buttons)
changed = time.monotonic()

while True:
    now = time.monotonic()
    online = supervisor.runtime.serial_connected
    if online and not connected:
        # Require a full debounce interval with all buttons up on this connection.
        armed = False
        changed = now
        print()
        print("YARRS-RFID 1")
    if online and (not connected or now - last_status >= 5):
        print("INFO STATUS FW=PiBeam-SIM READY")
        last_status = now
    connected = online

    # Active low. Emit only on a debounced press, never on hold or release.
    sample = tuple(button.value for button in buttons)
    if sample != candidate:
        candidate = sample
        changed = now
    elif now - changed >= 0.03:
        if connected and not armed:
            armed = all(candidate)
        elif connected and candidate != stable:
            for i in range(3):
                if stable[i] and not candidate[i]:
                    print("TAG " + uids[i])
        stable = candidate
        led.value = not all(stable)
    time.sleep(0.01)
