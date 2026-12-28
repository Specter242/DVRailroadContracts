# Changelog

## 0.6.0 (2026-12-28)

- Guests can use the Contracts kiosk in Multiplayer Rewrite. The host runs the contracts and purchases use the shared wallet. Everyone in a session needs 0.6.0.

## 0.5.2 (2026-12-27)

- On the Comms Tablet, Accept now lines up with the contract button you just tapped. Cancel is on the right.

## 0.5.1 (2026-12-23)

- With AI Engineer 0.21.0, Dispatch marks local freight assigned to a crew. Open the job to see the locomotive and its current work or queue status.

## 0.5.0 (2026-12-12)

- New: with the tutorial off, a new career can open at Coal Mine South, Iron Mine East, the Sawmill, or the Coal Power Plant with Coal Mine South and $3,000.
- New: each industry has its own traffic, with busy and quiet days. Cars come in larger groups, some at 14:00 or 19:00.
- New on the Comms Tablet's Contracts app: Dispatch finds jobs by station, Forecast shows coming traffic, and Yours has career milestones.
- Passenger contracts are scored on trips completed and on time. Trains you don't run can now cost you the contract.
- Fixed: loaded cars could be sent away from the industry they had arrived at when its day's order was full.
- Fixed: bridge cars that lost their job could be taken away from the interchange they started at.
- Fixed: skipped days and contracts on hold could count against cars at an industry.
- Fixed, in multiplayer: a player who rejoined couldn't see the booklets of jobs in progress.
- Fixed, in multiplayer: a passenger job with your own coaches could break saving and rejoining.
- In multiplayer, everyone needs 0.5.0.

## 0.4.2 (2026-12-11)

- Fixed: loaded cars waiting at a station no longer generate cross-map jobs to other stations.

## 0.4.1 (2026-12-01)

- A Contracts app on the Comms Tablet, when it is installed: your contracts and what needs you, the offers, each contract's cars, and taking, raising, lowering, keeping and ending contracts from anywhere, each asked first. Locomotives and coaches are still bought and sold at a station office's kiosk.
- Locomotives and coaches are paid for at the kiosk's cash register, like licenses and fees: insert your wallet or banknotes and confirm. Before, the money came straight out of your wallet.
- Fixed: a contract action confirmed on a kiosk screen left open past midnight was done on the new day's terms, not the ones shown. The kiosk now shows the new terms instead, and in multiplayer the host refuses one that a joined player asked for before midnight.
- Fixed, in multiplayer: a request the host refuses (a raise not yet earned, say) is taken back on the joined player's kiosk at once.
- Fixed: starting a new career with Mapify installed could hang on the loading screen.

## 0.3.0 (2026-11-28)

- Choose a new career's starting locomotive on the new-career screen: the DE2, the DM3 or the S060, or the JK3 if the Jk3 mod is installed. A steam start comes with a lighter and a shovel if your starting items don't have them.
- Cars bound for an industry go straight to its loading or unloading track when it has room, so work starts on arrival without a separate spotting job. When the track is full, they still go to the station yard.
- Fixed: the game's restoration locomotives counted as yours (free licenses, listed for sale). Licenses a career got this way are taken back once, unless you own that locomotive.
- Railroad Contracts stays off beside CareerRework and says why in the main menu: both change how a career starts and how its licenses are earned.

## 0.2.2 (2026-11-21)

- Performance improvements and bug fixes.
- Fixed: a job between the two interchanges could name the wrong interchange on its pickup page.

## 0.2.1 (2026-11-12)

- In multiplayer, a job turned in by a player who joined is paid straight into the railroad's cash. Before, its banknotes came out in the host's game, where that player couldn't take them.

## 0.2.0 (2026-11-11)

- A career's first contract starts as you take it, and its first cars come right away. Later contracts still start at midnight. A contract given up before its first midnight costs nothing.
- Cars come on the industry's request: each morning an industry orders its level's cars less those still in work, so cars you haven't moved yet aren't ordered again. An industry still waiting for its materials asks for less to ship.
- An industry with more kinds of cargo than carloads a day takes them all in turn; before, the same ones were left out every day.
- Ending a contract takes effect at midnight, and its penalty is charged then. Until midnight you can take it back with Keep level.
- When an interchange has no free track for new cars, they wait and the service comes again every 2.5 hours. The kiosk's Waiting for room row counts them.
- The bridge contract is offered once one of your contracts is at level 3. A bridge you already hold runs on.
- The kiosk shows how far each contract is toward a raise (L1 2/3d, then the Raise row's 2/3 days or needs >90%), and tells you when a raise is refused at midnight. Penalties you owe have a row of their own. Taking a contract says what ending it can cost, and how to sleep through the wait for its cars: Sleep Cooldown at Can always sleep.
- The comms radio's Clear no longer deletes a locomotive or coach you own; sell it at the kiosk. Selling your only locomotive warns you first.
- When a contract ends, its cars still on interchange tracks with no job taken are picked up at the next service, so they don't block new cars.
- In multiplayer, players who join can use the Contracts menu at any kiosk: take, raise, lower and end contracts, and buy and sell locomotives and coaches with the railroad's cash. The host still runs the contracts, and everyone needs the same version.
- In multiplayer, a player who joins is now recognized as one: the contracts run on the host only, and the interchange offices' job booklets come out for any player standing there.
- If Persistent Jobs changes in a way the mod can't work with, your contracts go on hold and the kiosk says so, with nothing scored or charged meanwhile. One car or track that goes wrong no longer stops the rest of the day's interchange service, and days the contracts were off for are not all scored at once.
- Needs Interchange Yards 0.1.7.

## 0.1.11 (2026-11-09)

- In multiplayer, stations no longer spawn locomotives, so a new career has only its one DE2.
- In multiplayer, players other than the host can take and hand in jobs at the interchange offices. Their jobs to and from the interchanges need Interchange Yards 0.1.7.
- While days last less than 24 hours, the kiosk's Contracts list has a Day length row: its page says how to set 24-hour days and what sleeping costs.

## 0.1.10 (2026-11-08)

- Each contract's page counts its cars still to move, out, in and waste, and its Cars row lists them by what each needs next, with car numbers and jobs; your contracts are listed most cars to move first.

## 0.1.9 (2026-11-07)

- Sell the vehicles you bought back at the kiosk's Sell vehicles: half what you paid, less what its repairs and refills cost, never less than a tenth. A wreck sells where it stands.
- A vehicle you buy is always new: it no longer takes the number and paint of one you cleared.

## 0.1.8 (2026-11-06)

- The short moves within a station, spotting cars at an industry and pulling its empties into storage, are shunting jobs: their papers say Shunting, and their IDs have SL or SU.
- Industries work each cargo where it's handled: at the Steel Mill, steel under the portal crane and deliveries at the factory dock, and likewise at the other industries' cranes, docks, silos, racks and log piles. Cars already being loaded or unloaded finish where they are.
- The interchanges are stations of their own, West Interchange (WI) and Northeast Interchange (NEI), with their own jobs, papers and booklets at their offices. Needs Interchange Yards 0.1.5.

## 0.1.7 (2026-11-06)

- Multiplayer: the job booklets at the interchange offices come out for any player there, not only the host.

## 0.1.6 (2026-11-05)

- Contract cars left on a station's tracks no longer disappear when you drive away. Persistent Jobs' "Suspend far away cars" leaves them alone, and brings back the other cars it put away as you return.
- The kiosk's "Cars without jobs" goes a page at a time: up and down turn the pages, and the title says which page you're on.

## 0.1.5 (2026-11-04)

- Coaches cost a third of what they did: a train of 2, 4 or 6 is $40,000, $80,000 or $120,000.
- Custom locomotives and coaches are priced like the stock ones of their kind, by weight, instead of by their own repair values, which ranged from far too cheap to over a million.
- A custom locomotive whose mod leaves its tender out of its set (the C-16) is sold with the tender.

## 0.1.4 (2026-11-04)

- Works with Career Manager API: Contracts is on its kiosk menu, last, after Stats.
- A car set out for pickup and then moved off the interchange is billed again at the next 06:00 service, instead of waiting there for good.
- The kiosk's Contracts list has a "Cars without jobs" row that says which contract cars have no job and why.
- The 06:00 service places its cars over a few frames instead of all at once, so the game hitches much less when it runs.
- Industries work their own cars. A car that reaches its industry gets a short job to spot it on the industry's track; the industry then loads or unloads it over time, faster at higher contract levels. A finished car goes out at once, joining the outbound job for the same place if it hasn't been taken yet. The kiosk's "Cars without jobs" says when each car will be ready.
- The mines' scrap gets loaded: before, its empties waited at the mine for good.

## 0.1.3 (2026-11-03)

- Buying a vehicle shows the whole result on the kiosk. One you can't afford is refused at once, with its price, your cash and how much you're short.
- Taking a contract says when its cars start coming: from 06:00 the morning after it starts at midnight, through the interchanges.
- Locomotives and coaches you buy arrive on a free track at the nearest interchange, like every other car. Bring coaches to a platform to board.

## 0.1.2 (2026-11-03)

- Quick-delivery bonus: from level 2, a contract job done within a day of its waybill pays 4, 6, 8 or 10% more (half on the second day, a quarter on the third), printed with the job's pay.
- Lowering or ending a contract costs a penalty, shown at the kiosk before you confirm. Three poor days in a row take a contract down two levels, with the penalty; a level 1 or 2 contract ends. A penalty your wallet can't cover is owed and taken as cash comes in.

## 0.1.1 (2026-11-03)

- Unity Mod Manager now checks for new versions and can install them.

## 0.1.0 (2026-11-03)

First release.

- Contracts with the stock map's industries, taken and managed at any station's career manager kiosk, in a Contracts menu of their own. A contract runs all of an industry's traffic: its products out, its materials in, its waste out.
- Cars come and go only through the two interchanges (Interchange Yards). Missing empties are ordered there; finished loads leave there.
- Contracts start at level 1 and grow a level at a time, once their performance has been good for three days.
- A bridge contract between the two interchanges: foreign loads arriving at one, bound for the other, both ways.
- Passenger contracts for the cities with Passenger Jobs installed: a daily timetable of trains run with coaches you own.
- A new career starts empty: one DE2 and the Manual Service license. Stations spawn no cars, jobs or locomotives; locomotives and coaches are bought at the kiosk, and a locomotive you buy comes with its license.
- A contract needs the licenses its cargo asks for. Shunting and Logistical Haul come with every career, and contract jobs don't count toward the concurrent job limit.
- Set the day duration to 24 hours: contracts are counted in game days.
