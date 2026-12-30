// YARRS RFID protocol v1; ESP32-C6 (Arduino ESP32) or Pico/H and Pico 2 W (Arduino-Pico).
// RC522 SPI breakout with 3.3 V power and signaling only.
#include <SPI.h>
#include <MFRC522.h>

#if defined(CONFIG_IDF_TARGET_ESP32C6)
constexpr uint8_t CsPin = 18;
constexpr uint8_t ResetPin = 22;
constexpr uint8_t ClockPin = 21;
constexpr uint8_t MisoPin = 20;
constexpr uint8_t MosiPin = 19;
#elif (defined(ARDUINO_RASPBERRY_PI_PICO) && defined(PICO_RP2040)) || \
      (defined(ARDUINO_RASPBERRY_PI_PICO_2W) && defined(PICO_RP2350))
constexpr uint8_t CsPin = 17;
constexpr uint8_t ResetPin = 20;
#else
#error "Select ESP32-C6 Dev Module, Raspberry Pi Pico (including Pico H), or Raspberry Pi Pico 2W."
#endif
MFRC522 reader(CsPin, ResetPin);
bool readerReady = false;
uint8_t readerVersion = 0;
uint32_t lastProbe = 0;
constexpr uint32_t RetryIntervalMs = 1000;
constexpr uint32_t HealthIntervalMs = 250;

void reportVersion(const char* message, uint8_t version) {
  Serial.print(message);
  Serial.print(" VERSION=0x");
  if (version < 0x10) Serial.print('0');
  Serial.println(version, HEX);
}

// Also verify the timer configuration and antenna state: a chip that lost
// power may respond to the version register again before it is initialized.
bool configurationHealthy() {
  return reader.PCD_ReadRegister(MFRC522::TModeReg) == 0x80 &&
         reader.PCD_ReadRegister(MFRC522::TPrescalerReg) == 0xA9 &&
         (reader.PCD_ReadRegister(MFRC522::TxControlReg) & 0x03) == 0x03;
}

void tryReader() {
  reader.PCD_Init();
  uint8_t version = reader.PCD_ReadRegister(MFRC522::VersionReg);
  uint8_t confirmVersion = reader.PCD_ReadRegister(MFRC522::VersionReg);
  readerReady = version != 0x00 && version != 0xFF &&
                version == confirmVersion && configurationHealthy();
  if (readerReady) {
    readerVersion = version;
    reportVersion("INFO RC522_READY", version);
  } else {
    reportVersion("ERR RC522_NOT_FOUND", version);
  }
  lastProbe = millis();
}

bool checkReader() {
  uint8_t version = reader.PCD_ReadRegister(MFRC522::VersionReg);
  if (version == readerVersion && configurationHealthy()) return true;

  readerReady = false;
  reportVersion("ERR RC522_LINK_LOST", version);
  lastProbe = millis();
  return false;
}

constexpr char Firmware[] = "0.2.0-alpha.1";
uint32_t lastStatus = 0;
void sendStatus() {
  Serial.print("INFO STATUS FW=");
  Serial.print(Firmware);
  Serial.println(readerReady ? " READY" : " OFFLINE");
  lastStatus = millis();
}

void setup() {
  Serial.begin(115200);
  // USB CDC may not be open yet: do not block indefinitely on the host.
  const uint32_t start = millis();
  while (!Serial && millis() - start < 2000) delay(10);
#if defined(CONFIG_IDF_TARGET_ESP32C6)
  SPI.begin(ClockPin, MisoPin, MosiPin, CsPin);
#else
  SPI.setRX(16);
  SPI.setTX(19);
  SPI.setSCK(18);
  SPI.begin();
#endif
  Serial.println("YARRS-RFID 1");
  tryReader();
}

void loop() {
  // Bounded command parser. Only STATUS followed by LF or CRLF is supported.
  static char command[8];
  static uint8_t used = 0;
  for (int i = 0; i < 16 && Serial.available(); ++i) {
    const int ch = Serial.read();
    if (ch == '\n') {
      if (used == 6 && memcmp(command, "STATUS", 6) == 0) sendStatus();
      used = 0;
    } else if (ch != '\r' && used < sizeof(command)) command[used++] = (char)ch;
  }
  if (Serial && millis() - lastStatus >= 5000) sendStatus();
  if (!readerReady) {
    if (millis() - lastProbe >= RetryIntervalMs) tryReader();
    delay(20);
    return;
  }
  if (millis() - lastProbe >= HealthIntervalMs) {
    lastProbe = millis();
    if (!checkReader()) return;
  }
  if (!Serial || !reader.PICC_IsNewCardPresent() || !reader.PICC_ReadCardSerial()) {
    delay(20);
    return;
  }
  // A card read was successful; avoid publishing it if the reader lost
  // its connection or configuration during the transaction.
  if (!checkReader()) return;
  const uint8_t n = reader.uid.size;
  if (n == 4 || n == 7 || n == 10) {
    const char hex[] = "0123456789ABCDEF";
    char line[25] = "TAG ";
    for (uint8_t i = 0; i < n; ++i) {
      const uint8_t b = reader.uid.uidByte[i];
      line[4 + 2 * i] = hex[b >> 4];
      line[5 + 2 * i] = hex[b & 0x0F];
    }
    line[4 + 2 * n] = '\0';
    Serial.println(line);
  } else {
    Serial.println("ERR UID_LENGTH");
  }
  reader.PICC_HaltA();
  reader.PCD_StopCrypto1();
  delay(20);
}
