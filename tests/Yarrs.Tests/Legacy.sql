CREATE TABLE Racer (Id TEXT PRIMARY KEY NOT NULL, Name TEXT NOT NULL CHECK(length(trim(Name)) > 0), Nickname TEXT NOT NULL, Contact TEXT NOT NULL);
                CREATE TABLE Credential (Id TEXT PRIMARY KEY NOT NULL, RacerId TEXT NOT NULL REFERENCES Racer(Id), Uid TEXT NOT NULL, ActivatedUtc TEXT NOT NULL, RevokedUtc TEXT);
                CREATE UNIQUE INDEX ActiveCredentialUid ON Credential(Uid) WHERE RevokedUtc IS NULL;
                CREATE TABLE RaceDay (Id TEXT PRIMARY KEY NOT NULL, Name TEXT NOT NULL, Date TEXT NOT NULL, Track TEXT NOT NULL);
                CREATE TABLE EventClass (Id TEXT PRIMARY KEY NOT NULL, EventId TEXT NOT NULL REFERENCES RaceDay(Id), Name TEXT NOT NULL COLLATE NOCASE, Discipline TEXT NOT NULL CHECK(Discipline IN ('Drag','Circuit')), UNIQUE(EventId, Name, Discipline), UNIQUE(Id, EventId));
                CREATE TABLE Registration (EventId TEXT NOT NULL, ClassId TEXT NOT NULL, RacerId TEXT NOT NULL REFERENCES Racer(Id), RegisteredUtc TEXT NOT NULL,
                    PRIMARY KEY(EventId, ClassId, RacerId), FOREIGN KEY(ClassId, EventId) REFERENCES EventClass(Id, EventId));
                PRAGMA user_version = 1;
