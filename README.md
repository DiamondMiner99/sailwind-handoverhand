# Sailwind Hand Over Hand

You can trim your sails by hauling the rope by hand, as well as by turning the winch.

## How it works

Every winch keeps its stock controls, mouse or keyboard, whichever the game's winch controls are set to. Click a winch
and you work it as in the stock game.

- Aim at a sail rope past its winch, its coil hanging on the winch, the rope lying on the deck or the heap at its end,
  and hold left click to take hold of it, with nothing in your hands. The rope you would take is outlined, as a winch
  is when you look at it, and its winch's text shows at the winch as if you were looking at the winch (with SailInfo,
  its trim and efficiency). Rope in front of a winch or an item is taken rather than what is behind it. You can take
  hold of a rope anywhere it reaches your hand. Your view stays free: you can look around and walk while you hold it.
  Let go of the button and the rope is made fast where it is. A rope lying on the deck is reached standing from a
  stride and a half away.
- Rope you take hold of stays lying where it lay. Only the rope near your hand comes up: from the deck back toward the
  winch up to your hand, and from your hand down to the deck and along it to where the rest lies. Rope that lay in
  curves between the winch and your hand is loose, and you take it up by moving away before any rope comes in; it comes
  up off the deck from your end, and a heap or coil on the way pays out. Moving back toward the winch only makes it
  looser.
- With `RopeTails` off there is no rope past the winch to take hold of. Then, with the winch controls on mouse, holding
  left click on a sail winch takes hold of its rope instead of turning the winch.
- Your hand is a point a little in front of your eyes, and a length of rope runs from where the rope leaves the deck to
  it. Move your hand away from the winch, by looking away or stepping back, and the rope comes in. Move it back toward
  the winch and the rope goes out with it.
- To haul a long way, walk away from the winch with the rope, as far as the rope goes. Or stay at the winch: pull
  away, let go, look back at the winch, take hold again and pull away again.
- Or roll the mouse wheel while you hold the rope: toward you hauls it in hand over hand where you stand, away from you
  lets it out, as with a mooring rope. Each click of the wheel is 30 centimeters of rope (`ScrollMeters`), and however
  fast you roll it the rope moves at most a meter a second (`HaulSpeed`). The load slows hauling as it does by hand, so on
  a heavy rope each click brings in less. Rope lying loose between the winch and your hand comes in first. Letting out
  stops once the rope's end reaches your hand; right click is the quick way to let a rope go. The wheel hauls only in
  first person with nothing else in your hands, since it zooms the ship camera and the follow view. `ScrollHaul` turns
  it off.
- With `KeyHaul` turned on, hold the middle mouse button (`HaulKey`) while you hold a rope to haul it in hand over hand
  where you stand, at a steady pace of a meter a second (`HaulSpeed`) until you let go of the key. The load slows it
  as it slows hauling by hand, and loose rope comes in first. A small sail comes in quickly this way, and a tall one is
  quicker on its winch. It works in the ship camera and the follow view too. `KeyHaul` is off by default.
- Movements of less than 5 centimeters either way do nothing, so a steady hand and the roll of the boat leave the rope
  where it is.
- Hold right click while you hold a rope to let it run out around the winch. A halyard always runs, since the sail's
  weight pulls it, and the sail comes down: a square sail drops open, and a sail that sets by hauling its halyard, like
  a gaff or junk sail, drops into its folds. A tall sail takes longer than a short one, and a strong wind slows it a
  little. With no wind pulling a sheet or brace, right click feeds it out by hand,
  slowly, and it goes slack. Once the wind pulls it, it runs, and faster the harder the wind pushes. A rope with its
  tail drawn runs through your hand and stops once its end reaches your hand; walk toward the winch to let out more.
  Rope lying loose between the winch and your hand is drawn in first, before any runs through your hand.
  Walking toward the winch also lets rope out.
- A rope with its tail drawn is held at one place and does not slide through your hand. Carry it back toward its winch
  when no rope goes out with it (it is all the way out, as with the sail down, or nothing pulls it out, as in a calm),
  and the rope between the winch and your hand goes loose: it sags, and with more of it lies on the deck in a loop
  out the way you came from and back to your feet. Walk away again and you take that up before the rope hauls. Let
  go, and it stays lying as it lay.
- A rope that went taut and made you let go falls from where it ended, short of your hand, not at your feet.
- Right click on a brace or jib sheet that nothing pulls also casts it off, with a click from the winch. It stays loose
  after you let go of it, and hauling the other brace or sheet of that sail swings the sail and drags it
  out. It is made fast again when you take hold of it or haul it in, or when anyone else works its winch. One rope of
  a sail is cast off at a time.
- While you hold a rope, right click does not use the item in your hand, including for the rest of a right click you
  are still holding when you let go. A right click you were already holding when you took hold of the rope does not
  run it until you press it again.
- Rope you take by its tail comes in step with your hand. The load slows you: walking away from the winch once the rope
  is taut and coming in, you go slower the harder it pulls (not while it is slack), and rope you pull in standing
  follows your hand no faster than that. Reaching back toward the winch standing slides your hand along the rope for the
  next pull and lets none out. Walk toward the winch and it goes out in step with you while the wind pulls it (past
  `RunPullThreshold`), or for a halyard, while its sail's weight does; with nothing pulling it, the rope only goes loose
  (above). Right click lets rope out whether it is pulled or not. On a rope with no tail drawn, letting rope out by
  moving your hand toward the winch is slowed by the load, so the roll of the boat does not creep a loaded rope out, and
  the load slows hauling too, more than it slows the stock winch, since you have no gearing to help, and never stops you
  completely.
- Hand movement that cannot move the rope, because the rope is already all the way in or out or the sail's other sheet
  or brace holds it, is slack, up to 15 centimeters. Moving back takes up the slack before any rope moves.
- The rope in your hand is a round rope with the same texture as the rope beside it, with the twist the same size. The
  texture moves as the rope comes in and goes out, the winch turns, and the stock winch sounds play, including the
  click when you take hold and when you let go.
- You hold the rope at one place along it. Walking away hauls it in step with you, as long as rope comes in. Once it
  gives no more, because it is all the way in or its sail's other sheet or brace holds it, it goes taut and holds you
  back to a crawl, stopping where it is, short of your hand, as you push on, and pushing a meter on past that, your grip
  goes and you let go of it.
  Looking around never lets go.
- For a rope with no tail drawn, load slows hauling (below), walking half a meter on past the slack lets go of a rope
  that gives no more, and you let go when you get more than `MaxWalkDistance` (12 meters) from where the rope leaves
  the deck.
- You also let go when you go into the water, open a menu, sleep, get into bed or enter a shipyard. Switching to the
  game's ship camera, or Sailwind Player Model's third person follow view, keeps the rope in your hands, as the game
  lets you keep working a winch there. You take hold in first person, since the game does not let you click things from
  those views. In them the camera turns without your hand, so you haul by walking back from the winch, and right click
  works as in first person.
- Letting go of a rope does not drop or throw the item in your hand.
- While you hold a rope, the winch's text stays up at the winch when you look away from it, so the trim and efficiency
  SailInfo shows there stay in view. Other things you look at while holding a rope do not show their text until you
  let go, and the stock arrows for the mouse winch are not shown.

The mod adds no text of its own to the screen.

## The rope's tail

Each sail rope has a tail past its winch: 5 meters, plus the rope hauled in. Hauling a rope in makes its tail longer and
letting it out makes it shorter.

- A tail starts coiled and hung on its winch, or on the lamp hook it is led to, and every tail is coiled again when
  you load a game or leave a shipyard. It hangs as a coil hangs on a belaying pin: a hank of loops all the same size, hanging from a short strap
  of the rope dropped over the drum. A longer rope makes a fatter hank. On a winch that stands on a rail, it hangs
  over the rail's inner edge, down the inside of the bulwark, outside frames that stand out below the rail; where
  the bulwark stands out too far, it hangs from the winch. Over a deck the loops would reach, they are shorter.
  Coils on a crowded mast hang close in at their own winches and can touch. A winch so low that a coil has no room to hang under it (one at the
  foot of a mast, its handles nearly on the deck) hangs its coil on its own rope instead when that rope runs up from
  it, as a halyard does: the coil hangs from a turn round the rope, a little in front of it, at about chest height,
  where you can take it standing. That is only where it hangs clear of the boat, of the winch and of the other winches
  and coils near it; a low halyard winch with another winch right above it on the mast has no room on its rope. A low
  winch whose rope runs across the boat, or has no room up its rope, has its coil coiled down flat on the deck at its
  foot, or on the deck below the step it stands on, the rope falling straight into the coil and its end tucked in. It
  goes on its own winch's side of the boat where it can, and a winch and its twin across the boat lay theirs as mirror
  images. Hang a coil on such a winch and it goes there.
- Take hold of a hung coil's rope and the coil comes off the winch onto the deck under it, as a coil is turned over onto
  the deck before its rope is worked, and its rope runs off the top. A coil lying on the deck stays where it is. The
  rope past your hand hangs down to the deck and runs along it to where it lies. Walk away from it and the rope comes up
  off the deck from your end, then off the coil, which stays put; once it is all up, its end drags after you. Walk back
  and what you bring lies down on the deck under your hand.
- Let go and the rope from the winch sags onto the deck and lies along it to where you stood, what hung from your hand
  falls in a heap there, and the rope past it stays lying where it lay. Elsewhere a short end lies out loose instead of
  in a heap. From a winch whose coil hangs over the rail, the rope comes over the rail's inner edge and down to the
  deck. Let go while standing off the boat and it falls at the
  foot of the winch, or off its rail onto the deck inside it.
- The end of a rope has a stopper knot, except on a hung coil.
- To coil it, hold right click on the winch or on the rope with nothing in your hands. You coil from the winch end, as
  at a pin: the rope comes up into loops in your hand. At the winch, the rest slides in along the deck, its end last.
  Walk along the rope as you coil and you pick it up where it lies. The rope back to the winch pays out of your loops as
  you go, and slips from your hand once you are further away than it reaches. Once it is all up, or within a moment of
  it, let go of right click near the winch and the coil hangs on it. Let go sooner, or further from the winch, and the
  coil drops flat at your feet, or in a heap where there is no room for it to lie flat, with the rest of the rope
  running on from it to where it still lies. Off the boat, it falls at the foot of the winch, or off its rail onto the
  deck inside it. You start a coil in first person, and can switch to the ship camera or Sailwind Player Model's follow
  view and keep coiling, and hang it from there.
- If the rope of a hung coil runs while you are not holding it, with the winch, a crewmate easing it or you hauling its
  pair, the coil comes off and falls at the foot of the winch, or off the rail onto the deck inside it, and the rope
  runs from there. A coil laid on the deck beside a low winch stays where it lies, and the rope runs out of it.
- The rope hanging from your hand swings as you move your hand or walk, as the boat rolls, and a little in the wind.
  So does a coil in your hand, and a coil hanging free on a winch, which never swings back into what it hangs against.
  Only rope in the air swings: rope that comes down onto the deck stays where it lies until the rope pulls it along,
  whatever the wind. Rope you hold or coil from off its boat keeps a fixed curve. `RopeSwing` in the config turns the
  swinging off.
- Rope the winch hauls in piles under the winch, and rope it lets out comes from that pile first, so rope lying on
  the deck stays where it lies. The rope from the winch comes down onto the top of the pile and lays more on there.
- A rope you let go of, a coil you drop and a coil that comes off its winch fall straight down to the deck as a
  dropped thing does, and settle where they lie as they land. `RopeFall` in the config turns that off, and the rope
  then lies on the deck at once.
- A coil hangs by a strap round its winch's barrel, behind or under the handle, where there is room for the rope
  between the handle and the drum, and on a mast the coil hangs under the handle's reach. Where there is not (a
  handle close down on its drum), the strap goes round the front or top of the drum. The coil hangs against what it
  hangs by, a mast or a bulwark, its loops bundled out from it. The game's own winches are measured from its files; on
  a modded boat's winch whose shape the mod cannot read, the strap goes in front and can come out as wide as its
  handles, and the log names that winch's mesh once.
- A rope with its tail drawn that goes taut as you walk quivers for a moment, more the faster you were walking.
  `RopeSwing` off turns that off too.
- The tail decides where you take hold of the rope, the loose rope you take up when you take it where it lay, and
  where its end is: you let go past it, and right click stops letting rope out once it reaches your hand. It does not
  change how hard the rope pulls or how fast it runs.
- Tails are drawn on boats within 60 meters, with the winch controls on mouse or keyboard.
- `RopeTails` in the config turns tails off. You then take hold of a rope by clicking its winch, with the winch
  controls on mouse.

## Lamp hooks

Any lamp hook you place on your boat can take a rope, so you can hang coils away from their winches and lead lines to
where you sail from.

- Coil a rope, and with the whole rope in your hand, let go of right click while looking at an empty lamp hook on the
  same boat. The coil hangs on the hook, and the rope runs from its winch along the deck to the hook and up to it. A
  coil you carry further than its rope reaches gets the rope it needs, so any hook on the boat works; dropped instead of
  hung, it falls as near you as its rope goes. A hook with a lantern on it, or with another rope on it, takes nothing.
- The rope is worked from the hook as from a winch: take hold of the coil there and haul by moving away from the hook.
  The coil stays on the hook while you work the rope and there is rope left for it, and rope you haul in goes onto it.
  Let go within reach of the hook and it is all coiled on the hook again. Let go further off and the rope lies where you
  let it go, the coil with it, and you can coil it and hang it again.
- The rope from the winch to the hook lies on the deck until you haul. Then it pulls tight from the winch to the hook,
  round a mast or deckhouse in its way, and it drops back to the deck when you let go or the rope goes loose. You take
  hold of the rope past the hook only. The winch itself works as always.
- To lead a rope back to its winch, coil it and hang it on the winch, looking at the winch or standing nearer it than the
  hook.
- Pick up the hook, sell it or hang a lantern on it, and its rope goes back to its winch, lying along the deck where it
  ran to the hook.
- Ropes on hooks are saved with your game.
- In multiplayer, a rope on a hook is shown on its hook to you only; crewmates see it from its winch.
- `HookLeads` in the config turns this off, and every rope goes back to its winch.

## What it covers

Every sail winch on a boat you own: sheets, braces, and the ropes that raise and furl sails. That includes the winches
Shipyard Expansion and More Sailwind Sails add.

The anchor winch, the mooring ropes and the steering wheel keep their stock controls. So do boats you do not own and
VR controllers.

## Rope travel

Each rope has a length of travel, the meters of rope that take it from one end of its range to the other. For a sheet
or a brace it is the distance its end of the sail swings between the sail's two limits. For a rope that raises or furls
a sail it is the sail's height. It is kept between 2 and 20 meters, and a rope whose sail cannot be measured gets 8.
`TravelScale` multiplies all of them.

Rope you take by its tail keeps up with your hand up to 10 meters a second, and never crosses more than twice its range
in a second, so a quick turn of the head moves a short rope's sail over a few frames. A rope with no tail drawn never
moves faster than four times the stock winch's top speed. Either way it catches up with your hand over the next frames.

For the first 30 holds of a session that move rope, each writes a line to the BepInEx log with how far your hand moved
out and in, how much rope came in, went out and ran, the rope's travel, and the most load and pull it saw. The travel
worked out for each rope is also logged when it is first worked out, and again when it changes (after a shipyard).
These are there to tune the settings.

## Load and wind

Load is the game's own number for how hard a rope pulls back, the same one the stock winch uses. On a sheet or brace it
grows with the wind in the sail. On a rope that raises or furls a sail, the sail's weight is part of it, so it is never
zero.

The stock winch slows to 1 - load / 50 of its speed, and never below about a fifth. Hauling a rope with no tail drawn
slows to 1 - `LoadMultiplier` x load / 50, and never below `LoadFloor`. A rope taken by its tail comes in step with
your hand, and the same share is how fast you walk away from the winch once it is taut and coming in, and how fast rope
you pull in standing comes, from your running speed (`WalkLoad`).

On a sheet or brace, right click goes by the pull on the rope: its load with the rope's own wind multiplier taken out,
which is roughly the wind across the sail in meters per second. A brace or jib sheet with slack in it, the one the sail
is not pressing on, has no pull. The rope runs at `RunRateGain` meters a second for each meter per second of pull past
`RunPullThreshold`, on top of `FeedSpeed`, and never faster than five times the stock winch at full speed. A run that
starts while the sail pulls the rope keeps its speed until you let go of right click. Holding Shift on a winch lets its
rope out at the winch's fastest crank (`WinchQuickRelease`; the game's own is twice that), so the winch is the steady way
to let a rope go and the rope in your hand the quick one.

A halyard always runs, whatever the wind. The sail comes down at `HalyardDropSpeed` meters of its height a second,
under half a second for a 4 meter sail and about a second for an 11 meter one. Wind pressing the sail against the
rigging slows it, to two thirds of that speed in a strong wind.

## Multiplayer

Works with Sailwind Co-op. Co-op already shares each rope's length with the rest of the crew, so they see your hauling
without anything else installed. A crewmate without this mod has the stock winch. A brace or jib sheet you cast off is
cast off on your machine: hauling its pair yourself pays it out for the whole crew (with Sailwind Co-op 0.7.1 or later),
but a crewmate hauling the pair does not.

With Sailwind Co-op 0.7.1 or later and Sailwind Player Model 0.2.3 or later on both machines, a crewmate holding a rope
holds it in their hands on your screen too: it lies where it lay, comes up off the deck into their hands, and falls
where they let it go. A coil they hang on a winch or drop on the deck, and rope they leave lying, lie the same for you
once they come to rest, for crewmates who join later too. Without those, each machine draws the coils and the rope on
the deck from the rope's length, so a crewmate's can lie differently from yours.

With Sailwind Player Model 0.2.3 or later, your body holds the rope with both hands, in the follow view and for your
crewmates, and in the follow view the rope runs through them. The hands go hand over hand as rope comes in while you
stand, and hold still while you walk with it. Coiling, one hand holds the coil and the other brings in each loop, and
your crewmates see you coil it. Without it, crewmates see you cranking the winch instead.

## For other mods

`SailwindHandOverHand.HandOverHandApi.TryGetHold` gives the held winch, where its rope leaves the deck, where the hand
holds it, the meters of rope that have run through the hands so far, and whether right click is letting it out.
`MovesRope` tells whether a hold moves a given rope now: the held rope, and a cast off brace or sheet while hauling its
pair pays it out. `ShowCrewHold` draws a crewmate's hold in their hands as posed (Sailwind Player Model calls it each
frame), and `TakeRopeLayChanges`, `GetRopeLay` and `SetRopeLay` carry how a rope rests from one machine to another
(Sailwind Co-op sends them). Read them by reflection so this mod stays optional.

## Installation

Requires BepInEx 5 (x64).

Extract the .zip into your Sailwind folder. The folder structure should look like:

```
BepInEx\
  plugins\
    SailwindHandOverHand\
      SailwindHandOverHand.dll
```

Built against Sailwind 1.0.6.

## Config

Options are in `BepInEx/config/com.diamondminer99.handoverhand.cfg` or the F1 menu if you have the
[BepInEx Configuration Manager](https://github.com/BepInEx/BepInEx.ConfigurationManager). Every option takes effect
right away, except `HandReach`, which applies from the next time you take hold of a rope.

| Setting | Default | What it does |
| --- | --- | --- |
| `Enabled` | true | Haul sail ropes by hand. While the ropes are drawn, the winches keep their stock controls. Turned off, ropes are worked only with their winches. |
| `RopeTails` | true | Draws the rope past each winch as a round rope, which you take hold of. Turned off, you take hold by clicking a winch with the winch controls on mouse, and only the length in your hand is drawn. |
| `RopeSwing` | true | Lets rope hanging from your hand, and coils, swing, and a rope gone taut quiver. Turned off, hanging rope keeps a fixed curve. |
| `RopeFall` | true | Lets a rope you let go of, a coil you drop, and a coil that comes off its winch fall to the deck. Turned off, it lies on the deck at once. |
| `HookLeads` | true | Coils hang on lamp hooks and ropes are led to them from their winches. Off: every rope goes back to its winch. |
| `CrewHolds` | true | With Sailwind Co-op and Sailwind Player Model, a rope a crewmate holds is drawn in their hands, lying where it lay and falling where they let it go. Off: Player Model draws a rope from the winch to their hand. |
| `HandReach` | 0.6 | How far in front of your eyes your hand is, in meters. |
| `MaxWalkDistance` | 12 | For a rope with no tail drawn, the farthest your hand can get from where the rope leaves the deck, in meters, before you let go. A rope with its tail drawn goes as far as it reaches from where you hold it: once taut, walking a meter on lets go. |
| `TravelScale` | 0.6 | Multiplies every rope's length of travel. Lower means fewer pulls. |
| `ScrollHaul` | true | While you hold a rope, the mouse wheel hauls it in (toward you) or lets it out (away from you) where you stand. First person only, with nothing else in your hands. |
| `ScrollMeters` | 0.3 | How much rope one click of the mouse wheel hauls in or lets out, in meters. Under load a click hauls in less. |
| `KeyHaul` | false | While you hold a rope, holding `HaulKey` hauls it in where you stand at a steady pace. |
| `HaulKey` | Mouse2 | The key for `KeyHaul`. Mouse2 is the middle mouse button. |
| `HaulSpeed` | 1 | How fast the mouse wheel and `HaulKey` haul a rope in when nothing pulls it, and the most the wheel lets out, in meters of rope per second. The load slows hauling. |
| `LoadMultiplier` | 1.25 | How much load slows hauling: your walk away from the winch with a taut rope coming in, and for a rope with no tail drawn, the rope itself. At 1 it slows you the way it slows the stock winch. Higher is harder. |
| `LoadFloor` | 0.15 | The slowest hauling gets under any load, as a share of hauling with no load. |
| `WalkLoad` | on | The load slows your walk away from the winch while the rope is taut and coming in, and how fast rope you pull in standing comes. A rope that gives no more holds you back to a crawl until your grip goes. Off: rope comes as fast as you walk or pull. |
| `RunPullThreshold` | 1 | How hard the wind has to pull a sheet or brace before right click runs it faster than `FeedSpeed`, and before it goes out with your hand as you move toward its winch. At or below it, right click also casts a brace or jib sheet off. |
| `RunRateGain` | 0.8 | How fast a sheet or brace runs with right click, in meters per second for each meter per second of pull past the threshold, on top of `FeedSpeed`. |
| `FeedSpeed` | 0.5 | How fast right click feeds a sheet or brace out by hand when nothing pulls it, in meters of rope per second. |
| `HalyardDropSpeed` | 10 | How fast a sail comes down when right click lets its halyard run, in meters of the sail's height per second. |
| `WinchQuickRelease` | 1 | How fast holding Shift on a winch lets its rope out, as a share of the winch's fastest crank. The game's own is 2. |

## Building

```
dotnet build src/SailwindHandOverHand/SailwindHandOverHand.csproj -c Release -p:GameDir="C:/Program Files (x86)/Steam/steamapps/common/Sailwind"
```

## License

MIT.
