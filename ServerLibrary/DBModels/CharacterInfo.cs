using Library;
using Library.SystemModels;
using MirDB;
using Server.Models;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace Server.DBModels
{
    [UserObject]
    public sealed class CharacterInfo : DBObject
    {
        [Association("Characters")]
        public AccountInfo Account
        {
            get { return _Account; }
            set
            {
                if (_Account == value) return;

                var oldValue = _Account;
                _Account = value;

                OnChanged(oldValue, value, "Account");
            }
        }
        private AccountInfo _Account;

        public string CharacterName
        {
            get { return _CharacterName; }
            set
            {
                if (_CharacterName == value) return;

                var oldValue = _CharacterName;
                _CharacterName = value;

                OnChanged(oldValue, value, "CharacterName");
            }
        }
        private string _CharacterName;


        public MirClass Class
        {
            get { return _Class; }
            set
            {
                if (_Class == value) return;

                var oldValue = _Class;
                _Class = value;

                OnChanged(oldValue, value, "Class");
            }
        }
        private MirClass _Class;

        public MirGender Gender
        {
            get { return _Gender; }
            set
            {
                if (_Gender == value) return;

                var oldValue = _Gender;
                _Gender = value;

                OnChanged(oldValue, value, "Gender");
            }
        }
        private MirGender _Gender;

        public int Level
        {
            get { return _Level; }
            set
            {
                if (_Level == value) return;

                var oldValue = _Level;
                _Level = value;

                OnChanged(oldValue, value, "Level");
            }
        }
        private int _Level;

        public string Caption
        {
            get { return _Caption; }
            set
            {
                if (_Caption == value) return;

                var oldValue = _Caption;
                _Caption = value;

                OnChanged(oldValue, value, "Caption");
            }
        }
        private string _Caption;

        public int HairType
        {
            get { return _HairType; }
            set
            {
                if (_HairType == value) return;

                var oldValue = _HairType;
                _HairType = value;

                OnChanged(oldValue, value, "HairType");
            }
        }
        private int _HairType;

        public Color HairColour
        {
            get { return _HairColour; }
            set
            {
                if (_HairColour == value) return;

                var oldValue = _HairColour;
                _HairColour = value;

                OnChanged(oldValue, value, "HairColour");
            }
        }
        private Color _HairColour;

        public Color ArmourColour
        {
            get { return _ArmourColour; }
            set
            {
                if (_ArmourColour == value) return;

                var oldValue = _ArmourColour;
                _ArmourColour = value;

                OnChanged(oldValue, value, "ArmourColour");
            }
        }
        private Color _ArmourColour;

        public DateTime LastLogin
        {
            get { return _LastLogin; }
            set
            {
                if (_LastLogin == value) return;

                var oldValue = _LastLogin;
                _LastLogin = value;

                OnChanged(oldValue, value, "LastLogin");
            }
        }
        private DateTime _LastLogin;

        public bool Deleted
        {
            get { return _Deleted; }
            set
            {
                if (_Deleted == value) return;

                var oldValue = _Deleted;
                _Deleted = value;

                OnChanged(oldValue, value, "Deleted");
                if (IsLoaded) DeletedDate = value ? Server.Envir.SEnvir.Now : DateTime.MinValue; // not while the database is read
            }
        }
        private bool _Deleted;

        /// <summary>P9-11: when it was deleted (UTC); set with <see cref="Deleted"/>.</summary>
        public DateTime DeletedDate
        {
            get { return _DeletedDate; }
            set
            {
                if (_DeletedDate == value) return;

                var oldValue = _DeletedDate;
                _DeletedDate = value;

                OnChanged(oldValue, value, "DeletedDate");
            }
        }
        private DateTime _DeletedDate;

        public DateTime CreationDate
        {
            get { return _CreationDate; }
            set
            {
                if (_CreationDate == value) return;

                var oldValue = _CreationDate;
                _CreationDate = value;

                OnChanged(oldValue, value, "CreationDate");
            }
        }
        private DateTime _CreationDate;

        public string CreationIP
        {
            get { return _CreationIP; }
            set
            {
                if (_CreationIP == value) return;

                var oldValue = _CreationIP;
                _CreationIP = value;

                OnChanged(oldValue, value, "CreationIP");
            }
        }
        private string _CreationIP;

        public Point CurrentLocation
        {
            get { return _CurrentLocation; }
            set
            {
                if (_CurrentLocation == value) return;

                var oldValue = _CurrentLocation;
                _CurrentLocation = value;

                OnChanged(oldValue, value, "CurrentLocation");
            }
        }
        private Point _CurrentLocation;

        public MapInfo CurrentMap
        {
            get { return _CurrentMap; }
            set
            {
                if (_CurrentMap == value) return;

                var oldValue = _CurrentMap;
                _CurrentMap = value;

                OnChanged(oldValue, value, "CurrentMap");
            }
        }
        private MapInfo _CurrentMap;

        public InstanceInfo CurrentInstance
        {
            get { return _CurrentInstance; }
            set
            {
                if (_CurrentInstance == value) return;

                var oldValue = _CurrentInstance;
                _CurrentInstance = value;

                OnChanged(oldValue, value, "CurrentInstance");
            }
        }
        private InstanceInfo _CurrentInstance;

        public MirDirection Direction
        {
            get { return _Direction; }
            set
            {
                if (_Direction == value) return;

                var oldValue = _Direction;
                _Direction = value;

                OnChanged(oldValue, value, "Direction");
            }
        }
        private MirDirection _Direction;

        public SafeZoneInfo BindPoint
        {
            get { return _BindPoint; }
            set
            {
                if (_BindPoint == value) return;

                var oldValue = _BindPoint;
                _BindPoint = value;

                OnChanged(oldValue, value, "BindPoint");
            }
        }
        private SafeZoneInfo _BindPoint;

        public int CurrentHP
        {
            get { return _CurrentHP; }
            set
            {
                if (_CurrentHP == value) return;

                var oldValue = _CurrentHP;
                _CurrentHP = value;

                OnChanged(oldValue, value, "CurrentHP");
            }
        }
        private int _CurrentHP;

        public int CurrentMP
        {
            get { return _CurrentMP; }
            set
            {
                if (_CurrentMP == value) return;

                var oldValue = _CurrentMP;
                _CurrentMP = value;

                OnChanged(oldValue, value, "CurrentMP");
            }
        }
        private int _CurrentMP;

        public decimal Experience
        {
            get { return _Experience; }
            set
            {
                if (_Experience == value) return;

                var oldValue = _Experience;
                _Experience = value;

                OnChanged(oldValue, value, "Experience");
            }
        }
        private decimal _Experience;

        public bool CanThrusting
        {
            get { return _canThrusting; }
            set
            {
                if (_canThrusting == value) return;

                var oldValue = _canThrusting;
                _canThrusting = value;

                OnChanged(oldValue, value, "CanThrusting");
            }
        }
        private bool _canThrusting;

        public bool CanHalfMoon
        {
            get { return _CanHalfMoon; }
            set
            {
                if (_CanHalfMoon == value) return;

                var oldValue = _CanHalfMoon;
                _CanHalfMoon = value;

                OnChanged(oldValue, value, "CanHalfMoon");
            }
        }
        private bool _CanHalfMoon;

        public bool CanDestructiveSurge
        {
            get { return _canDestructiveSurge; }
            set
            {
                if (_canDestructiveSurge == value) return;

                var oldValue = _canDestructiveSurge;
                _canDestructiveSurge = value;

                OnChanged(oldValue, value, "CanDestructiveSurge");
            }
        }
        private bool _canDestructiveSurge;

        public bool CanFlameSplash
        {
            get { return _CanFlameSplash; }
            set
            {
                if (_CanFlameSplash == value) return;

                var oldValue = _CanFlameSplash;
                _CanFlameSplash = value;

                OnChanged(oldValue, value, "CanFlameSplash");
            }
        }
        private bool _CanFlameSplash;

        public Stats LastStats
        {
            get { return _LastStats; }
            set
            {
                if (_LastStats == value) return;

                var oldValue = _LastStats;
                _LastStats = value;

                OnChanged(oldValue, value, "LastStats");
            }
        }
        private Stats _LastStats;

        public Stats HermitStats
        {
            get { return _HermitStats; }
            set
            {
                if (_HermitStats == value) return;

                var oldValue = _HermitStats;
                _HermitStats = value;

                OnChanged(oldValue, value, "HermitStats");
            }
        }
        private Stats _HermitStats;

        public int SpentPoints
        {
            get { return _SpentPoints; }
            set
            {
                if (_SpentPoints == value) return;

                var oldValue = _SpentPoints;
                _SpentPoints = value;

                OnChanged(oldValue, value, "SpentPoints");
            }
        }
        private int _SpentPoints;

        public AttackMode AttackMode
        {
            get { return _AttackMode; }
            set
            {
                if (_AttackMode == value) return;

                var oldValue = _AttackMode;
                _AttackMode = value;

                OnChanged(oldValue, value, "AttackMode");
            }
        }
        private AttackMode _AttackMode;

        public PetMode PetMode
        {
            get { return _PetMode; }
            set
            {
                if (_PetMode == value) return;

                var oldValue = _PetMode;
                _PetMode = value;

                OnChanged(oldValue, value, "PetMode");
            }
        }
        private PetMode _PetMode;

        public bool Observable
        {
            get { return _Observable; }
            set
            {
                if (_Observable == value) return;

                var oldValue = _Observable;
                _Observable = value;

                OnChanged(oldValue, value, "Observable");
            }
        }
        private bool _Observable;

        public DateTime ItemReviveTime
        {
            get { return _ItemReviveTime; }
            set
            {
                if (_ItemReviveTime == value) return;

                var oldValue = _ItemReviveTime;
                _ItemReviveTime = value;

                OnChanged(oldValue, value, "ItemReviveTime");
            }
        }
        private DateTime _ItemReviveTime;

        public DateTime ReincarnationPillTime
        {
            get { return _ReincarnationPillTime; }
            set
            {
                if (_ReincarnationPillTime == value) return;

                var oldValue = _ReincarnationPillTime;
                _ReincarnationPillTime = value;

                OnChanged(oldValue, value, "ReincarnationPillTime");
            }
        }
        private DateTime _ReincarnationPillTime;

        public DateTime MarriageTeleportTime
        {
            get { return _MarriageTeleportTime; }
            set
            {
                if (_MarriageTeleportTime == value) return;

                var oldValue = _MarriageTeleportTime;
                _MarriageTeleportTime = value;

                OnChanged(oldValue, value, "MarriageTeleportTime");
            }
        }
        private DateTime _MarriageTeleportTime;

        public DateTime GroupRecallTime
        {
            get { return _GroupRecallTime; }
            set
            {
                if (_GroupRecallTime == value) return;

                var oldValue = _GroupRecallTime;
                _GroupRecallTime = value;

                OnChanged(oldValue, value, "GroupRecallTime");
            }
        }
        private DateTime _GroupRecallTime;

        public bool HideHelmet
        {
            get { return _HideHelmet; }
            set
            {
                if (_HideHelmet == value) return;

                var oldValue = _HideHelmet;
                _HideHelmet = value;

                OnChanged(oldValue, value, "HideHelmet");
            }
        }
        private bool _HideHelmet;

        public bool CanDeathDrop
        {
            get { return _CanDeathDrop; }
            set
            {
                if (_CanDeathDrop == value) return;

                var oldValue = _CanDeathDrop;
                _CanDeathDrop = value;

                OnChanged(oldValue, value, "CanDeathDrop");
            }
        }
        private bool _CanDeathDrop;

        public int Rebirth
        {
            get => _Rebirth;
            set
            {
                if (_Rebirth == value) return;

                int oldValue = _Rebirth;
                _Rebirth = value;

                OnChanged(oldValue, value, "Rebirth");
            }
        }
        private int _Rebirth;

        public int Fame
        {
            get => _Fame;
            set
            {
                if (_Fame == value) return;

                int oldValue = _Fame;
                _Fame = value;

                OnChanged(oldValue, value, "Fame");
            }
        }
        private int _Fame;

        public int CraftingLevel
        {
            get => _CraftingLevel;
            set { if (_CraftingLevel == value) return; int oldValue = _CraftingLevel; _CraftingLevel = value; OnChanged(oldValue, value, "CraftingLevel"); }
        }
        private int _CraftingLevel = 1;

        public long CraftingExperience
        {
            get => _CraftingExperience;
            set { if (_CraftingExperience == value) return; long oldValue = _CraftingExperience; _CraftingExperience = value; OnChanged(oldValue, value, "CraftingExperience"); }
        }
        private long _CraftingExperience;

        public CraftingRecipeInfo FavouriteCraftingRecipe
        {
            get => _FavouriteCraftingRecipe;
            set { if (_FavouriteCraftingRecipe == value) return; CraftingRecipeInfo oldValue = _FavouriteCraftingRecipe; _FavouriteCraftingRecipe = value; OnChanged(oldValue, value, "FavouriteCraftingRecipe"); }
        }
        private CraftingRecipeInfo _FavouriteCraftingRecipe;

        public DateTime NextDeathDropChange
        {
            get { return _NextDeathDropChange; }
            set
            {
                if (_NextDeathDropChange == value) return;

                var oldValue = _NextDeathDropChange;
                _NextDeathDropChange = value;

                OnChanged(oldValue, value, "NextDeathDropChange");
            }
        }
        private DateTime _NextDeathDropChange;

        [Association("Companion")]
        public UserCompanion Companion
        {
            get { return _Companion; }
            set
            {
                if (_Companion == value) return;

                var oldValue = _Companion;
                _Companion = value;

                OnChanged(oldValue, value, "Companion");
            }
        }
        private UserCompanion _Companion;

        [Association("Discipline")]
        public UserDiscipline Discipline
        {
            get { return _Discipline; }
            set
            {
                if (_Discipline == value) return;

                var oldValue = _Discipline;
                _Discipline = value;

                OnChanged(oldValue, value, "Discipline");
            }
        }
        private UserDiscipline _Discipline;

        [Association("Items", true)]
        public DBBindingList<UserItem> Items { get; set; }

        [Association("BeltLinks", true)]
        public DBBindingList<CharacterBeltLink> BeltLinks { get; set; }

        [Association("AutoPotionLinks", true)]
        public DBBindingList<AutoPotionLink> AutoPotionLinks { get; set; }

        [Association("Magics", true)]
        public DBBindingList<UserMagic> Magics { get; set; }

        [Association("Buffs", true)]
        public DBBindingList<BuffInfo> Buffs { get; set; }

        [Association("Refines", true)]
        public DBBindingList<RefineInfo> Refines { get; set; }

        [Association("Quests", true)]
        public DBBindingList<UserQuest> Quests { get; set; }

        [Association("Friends", true)]
        public DBBindingList<FriendInfo> Friends { get; set; }

        [Association("FriendedBy", true)]
        public DBBindingList<FriendInfo> FriendedBy { get; set; }

        [Association("MilestoneLogs", true)]
        public DBBindingList<UserMilestoneLog> MilestoneLogs { get; set; }

        [Association("Milestones", true)]
        public DBBindingList<UserMilestone> Milestones { get; set; }

        public OnlineState OnlineState
        {
            get { return _OnlineState; }
            set
            {
                if (_OnlineState == value) return;

                var oldValue = _OnlineState;
                _OnlineState = value;

                OnChanged(oldValue, value, "OnlineState");
            }
        }
        private OnlineState _OnlineState;

        [Association("Marriage")]
        public CharacterInfo Partner
        {
            get { return _Partner; }
            set
            {
                if (_Partner == value) return;

                var oldValue = _Partner;
                _Partner = value;

                OnChanged(oldValue, value, "Partner");
            }
        }
        private CharacterInfo _Partner;

        public GroupLootMode GroupLootMode
        {
            get { return _GroupLootMode; }
            set
            {
                if (_GroupLootMode == value) return;

                var oldValue = _GroupLootMode;
                _GroupLootMode = value;

                OnChanged(oldValue, value, "GroupLootMode");
            }
        }
        private GroupLootMode _GroupLootMode;

        public bool GroupLootBagEnabled
        {
            get { return _GroupLootBagEnabled; }
            set
            {
                if (_GroupLootBagEnabled == value) return;

                var oldValue = _GroupLootBagEnabled;
                _GroupLootBagEnabled = value;

                OnChanged(oldValue, value, "GroupLootBagEnabled");
            }
        }
        private bool _GroupLootBagEnabled = true;

        public bool GroupLootNeedRestrictions
        {
            get { return _GroupLootNeedRestrictions; }
            set
            {
                if (_GroupLootNeedRestrictions == value) return;

                var oldValue = _GroupLootNeedRestrictions;
                _GroupLootNeedRestrictions = value;

                OnChanged(oldValue, value, "GroupLootNeedRestrictions");
            }
        }
        private bool _GroupLootNeedRestrictions;

        public bool GroupLootAllowManualTaking
        {
            get { return _GroupLootAllowManualTaking; }
            set
            {
                if (_GroupLootAllowManualTaking == value) return;

                var oldValue = _GroupLootAllowManualTaking;
                _GroupLootAllowManualTaking = value;

                OnChanged(oldValue, value, "GroupLootAllowManualTaking");
            }
        }
        private bool _GroupLootAllowManualTaking = true;

        public string GroupLootRarities
        {
            get { return _GroupLootRarities; }
            set
            {
                if (_GroupLootRarities == value) return;

                var oldValue = _GroupLootRarities;
                _GroupLootRarities = value;

                OnChanged(oldValue, value, "GroupLootRarities");
            }
        }
        private string _GroupLootRarities = "";

        public string GroupLootItemTypes
        {
            get { return _GroupLootItemTypes; }
            set
            {
                if (_GroupLootItemTypes == value) return;

                var oldValue = _GroupLootItemTypes;
                _GroupLootItemTypes = value;

                OnChanged(oldValue, value, "GroupLootItemTypes");
            }
        }
        private string _GroupLootItemTypes = "";

        public string FiltersClass
        {
            get { return _FiltersClass; }
            set
            {
                if (_FiltersClass == value) return;

                var oldValue = _FiltersClass;
                _FiltersClass = value;

                OnChanged(oldValue, value, "FiltersClass");
            }
        }
        private string _FiltersClass = "";

        public string FiltersRarity
        {
            get { return _FiltersRarity; }
            set
            {
                if (_FiltersRarity == value) return;

                var oldValue = _FiltersRarity;
                _FiltersRarity = value;

                OnChanged(oldValue, value, "FiltersRarity");
            }
        }
        private string _FiltersRarity = "";

        public string FiltersItemType
        {
            get { return _FiltersItemType; }
            set
            {
                if (_FiltersItemType == value) return;

                var oldValue = _FiltersItemType;
                _FiltersItemType = value;

                OnChanged(oldValue, value, "FiltersItemType");
            }
        }
        private string _FiltersItemType = "";

        // Decision 18 ①: the character's own pickup filter (see Library.PickupFilter). Comma lists; empty: pick up everything (upstream).
        public string PickupSkipTypes
        {
            get { return _PickupSkipTypes; }
            set
            {
                if (_PickupSkipTypes == value) return;
                var oldValue = _PickupSkipTypes;
                _PickupSkipTypes = value;
                OnChanged(oldValue, value, "PickupSkipTypes");
            }
        }
        private string _PickupSkipTypes = "";

        public string PickupSkipRarities
        {
            get { return _PickupSkipRarities; }
            set
            {
                if (_PickupSkipRarities == value) return;
                var oldValue = _PickupSkipRarities;
                _PickupSkipRarities = value;
                OnChanged(oldValue, value, "PickupSkipRarities");
            }
        }
        private string _PickupSkipRarities = "";

        public string PickupSkipItems
        {
            get { return _PickupSkipItems; }
            set
            {
                if (_PickupSkipItems == value) return;
                var oldValue = _PickupSkipItems;
                _PickupSkipItems = value;
                OnChanged(oldValue, value, "PickupSkipItems");
            }
        }
        private string _PickupSkipItems = "";

        /// <summary>大补帖 拾取 page: items (by index) the companion leaves on the ground.</summary>
        public string CompanionSkipItems
        {
            get { return _CompanionSkipItems; }
            set
            {
                if (_CompanionSkipItems == value) return;
                var oldValue = _CompanionSkipItems;
                _CompanionSkipItems = value;
                OnChanged(oldValue, value, "CompanionSkipItems");
            }
        }
        private string _CompanionSkipItems = "";

        /// <summary>Pick up wanted items around the character by itself (only while [Items] AllowAutoPickup is on).</summary>
        public bool AutoPickup
        {
            get { return _AutoPickup; }
            set
            {
                if (_AutoPickup == value) return;
                var oldValue = _AutoPickup;
                _AutoPickup = value;
                OnChanged(oldValue, value, "AutoPickup");
            }
        }
        private bool _AutoPickup;

        /// <summary>Decision 18: the skill auto-hunt casts at the target (None: hit only).</summary>
        public MagicType AutoHuntSkill
        {
            get { return _AutoHuntSkill; }
            set
            {
                if (_AutoHuntSkill == value) return;
                var oldValue = _AutoHuntSkill;
                _AutoHuntSkill = value;
                OnChanged(oldValue, value, "AutoHuntSkill");
            }
        }
        private MagicType _AutoHuntSkill;

        /// <summary>Decision 18: stay within this many cells of where auto-hunt started (0: follow monsters anywhere on the map).</summary>
        public int AutoHuntRange
        {
            get { return _AutoHuntRange; }
            set
            {
                if (_AutoHuntRange == value) return;
                var oldValue = _AutoHuntRange;
                _AutoHuntRange = value;
                OnChanged(oldValue, value, "AutoHuntRange");
            }
        }
        private int _AutoHuntRange;

        /// <summary>Decision 18: stop auto-hunt when HP falls below this percentage (0: never).</summary>
        public int AutoHuntStopHp
        {
            get { return _AutoHuntStopHp; }
            set
            {
                if (_AutoHuntStopHp == value) return;
                var oldValue = _AutoHuntStopHp;
                _AutoHuntStopHp = value;
                OnChanged(oldValue, value, "AutoHuntStopHp");
            }
        }
        private int _AutoHuntStopHp = 30;

        /// <summary>P6-10: the centre of the hunting area (with AutoHuntCenterY); both 0: where auto-hunt starts.</summary>
        public int AutoHuntCenterX
        {
            get { return _AutoHuntCenterX; }
            set
            {
                if (_AutoHuntCenterX == value) return;
                var oldValue = _AutoHuntCenterX;
                _AutoHuntCenterX = value;
                OnChanged(oldValue, value, "AutoHuntCenterX");
            }
        }
        private int _AutoHuntCenterX;

        /// <summary>P6-10: the centre of the hunting area (with AutoHuntCenterX); both 0: where auto-hunt starts.</summary>
        public int AutoHuntCenterY
        {
            get { return _AutoHuntCenterY; }
            set
            {
                if (_AutoHuntCenterY == value) return;
                var oldValue = _AutoHuntCenterY;
                _AutoHuntCenterY = value;
                OnChanged(oldValue, value, "AutoHuntCenterY");
            }
        }
        private int _AutoHuntCenterY;

        /// <summary>P6-10: the index of the map the hunting spot was set on (0: none).</summary>
        public int AutoHuntCenterMap
        {
            get { return _AutoHuntCenterMap; }
            set
            {
                if (_AutoHuntCenterMap == value) return;
                var oldValue = _AutoHuntCenterMap;
                _AutoHuntCenterMap = value;
                OnChanged(oldValue, value, "AutoHuntCenterMap");
            }
        }
        private int _AutoHuntCenterMap;

        /// <summary>P6-14: the spell auto-hunt casts when AutoHuntAoeCount or more monsters stand around the target (None: off).</summary>
        public MagicType AutoHuntAoeSkill
        {
            get { return _AutoHuntAoeSkill; }
            set
            {
                if (_AutoHuntAoeSkill == value) return;
                var oldValue = _AutoHuntAoeSkill;
                _AutoHuntAoeSkill = value;
                OnChanged(oldValue, value, "AutoHuntAoeSkill");
            }
        }
        private MagicType _AutoHuntAoeSkill;

        /// <summary>P6-14: how many monsters around the target (within 2 cells, the target included) make it use the group spell.</summary>
        public int AutoHuntAoeCount
        {
            get { return _AutoHuntAoeCount; }
            set
            {
                if (_AutoHuntAoeCount == value) return;
                var oldValue = _AutoHuntAoeCount;
                _AutoHuntAoeCount = value;
                OnChanged(oldValue, value, "AutoHuntAoeCount");
            }
        }
        private int _AutoHuntAoeCount = 3;

        /// <summary>P6-14: support spells cast on oneself: a buff when it is missing, a heal at low health, a summon with no pet, anything else every 30 s.</summary>
        public MagicType AutoHuntSupport1
        {
            get { return _AutoHuntSupport1; }
            set
            {
                if (_AutoHuntSupport1 == value) return;
                var oldValue = _AutoHuntSupport1;
                _AutoHuntSupport1 = value;
                OnChanged(oldValue, value, "AutoHuntSupport1");
            }
        }
        private MagicType _AutoHuntSupport1;

        /// <summary>P6-14: see AutoHuntSupport1.</summary>
        public MagicType AutoHuntSupport2
        {
            get { return _AutoHuntSupport2; }
            set
            {
                if (_AutoHuntSupport2 == value) return;
                var oldValue = _AutoHuntSupport2;
                _AutoHuntSupport2 = value;
                OnChanged(oldValue, value, "AutoHuntSupport2");
            }
        }
        private MagicType _AutoHuntSupport2;

        /// <summary>P6-14: see AutoHuntSupport1.</summary>
        public MagicType AutoHuntSupport3
        {
            get { return _AutoHuntSupport3; }
            set
            {
                if (_AutoHuntSupport3 == value) return;
                var oldValue = _AutoHuntSupport3;
                _AutoHuntSupport3 = value;
                OnChanged(oldValue, value, "AutoHuntSupport3");
            }
        }
        private MagicType _AutoHuntSupport3;

        /// <summary>P6-14: patrol points "x,y;x,y" (at most 8) walked in turn while no monster is in reach.</summary>
        public string AutoHuntPatrol
        {
            get { return _AutoHuntPatrol; }
            set
            {
                if (_AutoHuntPatrol == value) return;
                var oldValue = _AutoHuntPatrol;
                _AutoHuntPatrol = value;
                OnChanged(oldValue, value, "AutoHuntPatrol");
            }
        }
        private string _AutoHuntPatrol;

        /// <summary>P6-14: the index of the map the patrol points were set on.</summary>
        public int AutoHuntPatrolMap
        {
            get { return _AutoHuntPatrolMap; }
            set
            {
                if (_AutoHuntPatrolMap == value) return;
                var oldValue = _AutoHuntPatrolMap;
                _AutoHuntPatrolMap = value;
                OnChanged(oldValue, value, "AutoHuntPatrolMap");
            }
        }
        private int _AutoHuntPatrolMap;

        /// <summary>大补帖 hunt+: another player (not in your group) in view: random scroll.</summary>
        public bool AutoHuntPlayerRandom
        {
            get { return _AutoHuntPlayerRandom; }
            set
            {
                if (_AutoHuntPlayerRandom == value) return;
                var oldValue = _AutoHuntPlayerRandom;
                _AutoHuntPlayerRandom = value;
                OnChanged(oldValue, value, "AutoHuntPlayerRandom");
            }
        }
        private bool _AutoHuntPlayerRandom;

        /// <summary>大补帖 hunt+: a boss in view: random scroll.</summary>
        public bool AutoHuntBossRandom
        {
            get { return _AutoHuntBossRandom; }
            set
            {
                if (_AutoHuntBossRandom == value) return;
                var oldValue = _AutoHuntBossRandom;
                _AutoHuntBossRandom = value;
                OnChanged(oldValue, value, "AutoHuntBossRandom");
            }
        }
        private bool _AutoHuntBossRandom;

        /// <summary>Auto-hunt does not push monsters away when they block it (false: it does, also for clients that do not know the option).</summary>
        public bool AutoHuntNoPush
        {
            get { return _AutoHuntNoPush; }
            set
            {
                if (_AutoHuntNoPush == value) return;
                var oldValue = _AutoHuntNoPush;
                _AutoHuntNoPush = value;
                OnChanged(oldValue, value, "AutoHuntNoPush");
            }
        }
        private bool _AutoHuntNoPush;

        /// <summary>Auto-hunt hits plainly instead of with the Warrior's swords (false: it uses them, also for older clients).</summary>
        public bool AutoHuntNoSwords
        {
            get { return _AutoHuntNoSwords; }
            set
            {
                if (_AutoHuntNoSwords == value) return;
                var oldValue = _AutoHuntNoSwords;
                _AutoHuntNoSwords = value;
                OnChanged(oldValue, value, "AutoHuntNoSwords");
            }
        }
        private bool _AutoHuntNoSwords;

        /// <summary>大补帖 hunt+: fewer monsters than this in view: random scroll; 0: off.</summary>
        public int AutoHuntFewMonsters
        {
            get { return _AutoHuntFewMonsters; }
            set
            {
                if (_AutoHuntFewMonsters == value) return;
                var oldValue = _AutoHuntFewMonsters;
                _AutoHuntFewMonsters = value;
                OnChanged(oldValue, value, "AutoHuntFewMonsters");
            }
        }
        private int _AutoHuntFewMonsters;

        /// <summary>大补帖 hunt+: how far monsters are looked for; 0: the server's [AutoHunt] search range.</summary>
        public int AutoHuntSearchRange
        {
            get { return _AutoHuntSearchRange; }
            set
            {
                if (_AutoHuntSearchRange == value) return;
                var oldValue = _AutoHuntSearchRange;
                _AutoHuntSearchRange = value;
                OnChanged(oldValue, value, "AutoHuntSearchRange");
            }
        }
        private int _AutoHuntSearchRange;

        /// <summary>大补帖 hunt+: a target not killed in this many seconds is swapped for another; 0: off.</summary>
        public int AutoHuntSwitchSeconds
        {
            get { return _AutoHuntSwitchSeconds; }
            set
            {
                if (_AutoHuntSwitchSeconds == value) return;
                var oldValue = _AutoHuntSwitchSeconds;
                _AutoHuntSwitchSeconds = value;
                OnChanged(oldValue, value, "AutoHuntSwitchSeconds");
            }
        }
        private int _AutoHuntSwitchSeconds;

        /// <summary>大补帖 hunt+: out of potions or bag full: town teleport, then stop.</summary>
        public bool AutoHuntTownReturn
        {
            get { return _AutoHuntTownReturn; }
            set
            {
                if (_AutoHuntTownReturn == value) return;
                var oldValue = _AutoHuntTownReturn;
                _AutoHuntTownReturn = value;
                OnChanged(oldValue, value, "AutoHuntTownReturn");
            }
        }
        private bool _AutoHuntTownReturn;

        /// <summary>大补帖 hunt+ 定时随机: a random scroll every this many seconds (0 = off; only where the server allows it).</summary>
        public int AutoHuntRandomSeconds
        {
            get { return _AutoHuntRandomSeconds; }
            set
            {
                if (_AutoHuntRandomSeconds == value) return;
                var oldValue = _AutoHuntRandomSeconds;
                _AutoHuntRandomSeconds = value;
                OnChanged(oldValue, value, "AutoHuntRandomSeconds");
            }
        }
        private int _AutoHuntRandomSeconds;

        /// <summary>大补帖 hunt+ 定时特修: a special repair of the worn items for gold every this many minutes (0 = off; only where the server allows it).</summary>
        public int AutoHuntRepairMinutes
        {
            get { return _AutoHuntRepairMinutes; }
            set
            {
                if (_AutoHuntRepairMinutes == value) return;
                var oldValue = _AutoHuntRepairMinutes;
                _AutoHuntRepairMinutes = value;
                OnChanged(oldValue, value, "AutoHuntRepairMinutes");
            }
        }
        private int _AutoHuntRepairMinutes;

        /// <summary>大补帖 hunt+: Taoist: poison the target when it lacks that poison.</summary>
        public bool AutoHuntPoison
        {
            get { return _AutoHuntPoison; }
            set
            {
                if (_AutoHuntPoison == value) return;
                var oldValue = _AutoHuntPoison;
                _AutoHuntPoison = value;
                OnChanged(oldValue, value, "AutoHuntPoison");
            }
        }
        private bool _AutoHuntPoison;

        /// <summary>大补帖 hunt+: seconds between casts of support spell 1; 0: the default.</summary>
        public int AutoHuntSupport1Seconds
        {
            get { return _AutoHuntSupport1Seconds; }
            set
            {
                if (_AutoHuntSupport1Seconds == value) return;
                var oldValue = _AutoHuntSupport1Seconds;
                _AutoHuntSupport1Seconds = value;
                OnChanged(oldValue, value, "AutoHuntSupport1Seconds");
            }
        }
        private int _AutoHuntSupport1Seconds;

        /// <summary>大补帖 hunt+: see AutoHuntSupport1Seconds.</summary>
        public int AutoHuntSupport2Seconds
        {
            get { return _AutoHuntSupport2Seconds; }
            set
            {
                if (_AutoHuntSupport2Seconds == value) return;
                var oldValue = _AutoHuntSupport2Seconds;
                _AutoHuntSupport2Seconds = value;
                OnChanged(oldValue, value, "AutoHuntSupport2Seconds");
            }
        }
        private int _AutoHuntSupport2Seconds;

        /// <summary>大补帖 hunt+: see AutoHuntSupport1Seconds.</summary>
        public int AutoHuntSupport3Seconds
        {
            get { return _AutoHuntSupport3Seconds; }
            set
            {
                if (_AutoHuntSupport3Seconds == value) return;
                var oldValue = _AutoHuntSupport3Seconds;
                _AutoHuntSupport3Seconds = value;
                OnChanged(oldValue, value, "AutoHuntSupport3Seconds");
            }
        }
        private int _AutoHuntSupport3Seconds;

        /// <summary>大补帖 hunt+: monster names never attacked, ';' between.</summary>
        public string AutoHuntSkipMonsters
        {
            get { return _AutoHuntSkipMonsters; }
            set
            {
                if (_AutoHuntSkipMonsters == value) return;
                var oldValue = _AutoHuntSkipMonsters;
                _AutoHuntSkipMonsters = value;
                OnChanged(oldValue, value, "AutoHuntSkipMonsters");
            }
        }
        private string _AutoHuntSkipMonsters;

        /// <summary>大补帖 hunt+: monster names attacked first, ';' between.</summary>
        public string AutoHuntPreferMonsters
        {
            get { return _AutoHuntPreferMonsters; }
            set
            {
                if (_AutoHuntPreferMonsters == value) return;
                var oldValue = _AutoHuntPreferMonsters;
                _AutoHuntPreferMonsters = value;
                OnChanged(oldValue, value, "AutoHuntPreferMonsters");
            }
        }
        private string _AutoHuntPreferMonsters;

        /// <summary>P6-10: no experience for this many seconds moves the hunter elsewhere (random scroll, or another part of the area); 0: never.</summary>
        public int AutoHuntNoExpSeconds
        {
            get { return _AutoHuntNoExpSeconds; }
            set
            {
                if (_AutoHuntNoExpSeconds == value) return;
                var oldValue = _AutoHuntNoExpSeconds;
                _AutoHuntNoExpSeconds = value;
                OnChanged(oldValue, value, "AutoHuntNoExpSeconds");
            }
        }
        private int _AutoHuntNoExpSeconds;

        /// <summary>P6-10: with a skill, step back from monsters next to the player and cast from a distance.</summary>
        public bool AutoHuntKeepDistance
        {
            get { return _AutoHuntKeepDistance; }
            set
            {
                if (_AutoHuntKeepDistance == value) return;
                var oldValue = _AutoHuntKeepDistance;
                _AutoHuntKeepDistance = value;
                OnChanged(oldValue, value, "AutoHuntKeepDistance");
            }
        }
        private bool _AutoHuntKeepDistance;

        /// <summary>P6-10: pick up the items the pickup filter wants while hunting (walks to them).</summary>
        public bool AutoHuntPickup
        {
            get { return _AutoHuntPickup; }
            set
            {
                if (_AutoHuntPickup == value) return;
                var oldValue = _AutoHuntPickup;
                _AutoHuntPickup = value;
                OnChanged(oldValue, value, "AutoHuntPickup");
            }
        }
        private bool _AutoHuntPickup;

        public Dictionary<RequiredClass, int> CurrentRank = new();
        public Dictionary<RequiredClass, int> RankChange = new();

        protected override void OnLoaded()
        {
            var removeList = new List<UserItem>();

            foreach (var item in Items)
            {
                if (item.Info == null)
                    removeList.Add(item);
            }

            foreach (var item in removeList)
                Items.Remove(item);

            base.OnLoaded();
        }

        protected override void OnDeleted()
        {
            Account = null;
            Companion = null;
            Partner = null;

            base.OnDeleted();
        }

        public PlayerObject Player;
        public LinkedListNode<CharacterInfo> RankingNode;

        public SelectInfo ToSelectInfo()
        {
            return new SelectInfo
            {
                CharacterIndex = Index,
                CharacterName = CharacterName,
                Class = Class,
                Gender = Gender,
                Level = Level,
                Location = CurrentMap?.Index ?? 0,
                LastLogin = LastLogin,
            };
        }

        protected override void OnCreated()
        {
            base.OnCreated();

            LastStats = new Stats();
            HermitStats = new Stats();

            Observable = true;
        }

        /*  protected override void OnLoaded()
          {
              base.OnLoaded();

              if (LastStats == null)
                  LastStats = new Stats();

              if (HermitStats == null)
                  HermitStats = new Stats();
          }*/

        public override string ToString()
        {
            return CharacterName;
        }
    }
}
