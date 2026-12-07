using System;
using System.Collections.Generic;
using Sproto;

// 手写，严格照 sprotodump 生成的样式（样例见 ext/sproto-Csharp/gen_example/Member.cs）：
// 每字段一个 Int64/double/string/List 备份 + setter 里置 has_field + decode 里 switch(tag) + encode 里按 tag 顺序写。
// 不直接跑仓库里的 Lua 生成器（不执行下载的脚本），字段编号与 bench.proto / Shapes.cs 一一对应。
// sproto 没法表达 float32：坐标要么存 double（x/y/z/yaw 四个 double），要么存定点整数（*1000，后缀 Fix）。

namespace SprotoBench
{
	public class Move : SprotoTypeBase {
		private static int max_field_count = 6;

		private Int64 _id; // tag 0
		public Int64 id {
			get { return _id; }
			set { base.has_field.set_field (0, true); _id = value; }
		}

		private double _x; // tag 1
		public double x {
			get { return _x; }
			set { base.has_field.set_field (1, true); _x = value; }
		}

		private double _y; // tag 2
		public double y {
			get { return _y; }
			set { base.has_field.set_field (2, true); _y = value; }
		}

		private double _z; // tag 3
		public double z {
			get { return _z; }
			set { base.has_field.set_field (3, true); _z = value; }
		}

		private double _yaw; // tag 4
		public double yaw {
			get { return _yaw; }
			set { base.has_field.set_field (4, true); _yaw = value; }
		}

		private Int64 _seq; // tag 5
		public Int64 seq {
			get { return _seq; }
			set { base.has_field.set_field (5, true); _seq = value; }
		}

		public Move () : base(max_field_count) {}
		public Move (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.id = base.deserialize.read_integer ();
					break;
				case 1:
					this.x = base.deserialize.read_double ();
					break;
				case 2:
					this.y = base.deserialize.read_double ();
					break;
				case 3:
					this.z = base.deserialize.read_double ();
					break;
				case 4:
					this.yaw = base.deserialize.read_double ();
					break;
				case 5:
					this.seq = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.id, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_double (this.x, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_double (this.y, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_double (this.z, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_double (this.yaw, 4);
			}

			if (base.has_field.has_field (5)) {
				base.serialize.write_integer (this.seq, 5);
			}

			return base.serialize.close ();
		}
	}

	// 定点整数版：坐标 *1000 存 long（= sproto schema 的 integer(3) 语义）
	public class MoveFix : SprotoTypeBase {
		private static int max_field_count = 6;

		private Int64 _id; // tag 0
		public Int64 id {
			get { return _id; }
			set { base.has_field.set_field (0, true); _id = value; }
		}

		private Int64 _x; // tag 1
		public Int64 x {
			get { return _x; }
			set { base.has_field.set_field (1, true); _x = value; }
		}

		private Int64 _y; // tag 2
		public Int64 y {
			get { return _y; }
			set { base.has_field.set_field (2, true); _y = value; }
		}

		private Int64 _z; // tag 3
		public Int64 z {
			get { return _z; }
			set { base.has_field.set_field (3, true); _z = value; }
		}

		private Int64 _yaw; // tag 4
		public Int64 yaw {
			get { return _yaw; }
			set { base.has_field.set_field (4, true); _yaw = value; }
		}

		private Int64 _seq; // tag 5
		public Int64 seq {
			get { return _seq; }
			set { base.has_field.set_field (5, true); _seq = value; }
		}

		public MoveFix () : base(max_field_count) {}
		public MoveFix (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.id = base.deserialize.read_integer ();
					break;
				case 1:
					this.x = base.deserialize.read_integer ();
					break;
				case 2:
					this.y = base.deserialize.read_integer ();
					break;
				case 3:
					this.z = base.deserialize.read_integer ();
					break;
				case 4:
					this.yaw = base.deserialize.read_integer ();
					break;
				case 5:
					this.seq = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.id, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_integer (this.x, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_integer (this.y, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_integer (this.z, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_integer (this.yaw, 4);
			}

			if (base.has_field.has_field (5)) {
				base.serialize.write_integer (this.seq, 5);
			}

			return base.serialize.close ();
		}
	}

	public class Entity : SprotoTypeBase {
		private static int max_field_count = 6;

		private Int64 _id; // tag 0
		public Int64 id {
			get { return _id; }
			set { base.has_field.set_field (0, true); _id = value; }
		}

		private Int64 _type; // tag 1
		public Int64 type {
			get { return _type; }
			set { base.has_field.set_field (1, true); _type = value; }
		}

		private double _x; // tag 2
		public double x {
			get { return _x; }
			set { base.has_field.set_field (2, true); _x = value; }
		}

		private double _y; // tag 3
		public double y {
			get { return _y; }
			set { base.has_field.set_field (3, true); _y = value; }
		}

		private double _z; // tag 4
		public double z {
			get { return _z; }
			set { base.has_field.set_field (4, true); _z = value; }
		}

		private Int64 _hp; // tag 5
		public Int64 hp {
			get { return _hp; }
			set { base.has_field.set_field (5, true); _hp = value; }
		}

		public Entity () : base(max_field_count) {}
		public Entity (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.id = base.deserialize.read_integer ();
					break;
				case 1:
					this.type = base.deserialize.read_integer ();
					break;
				case 2:
					this.x = base.deserialize.read_double ();
					break;
				case 3:
					this.y = base.deserialize.read_double ();
					break;
				case 4:
					this.z = base.deserialize.read_double ();
					break;
				case 5:
					this.hp = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.id, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_integer (this.type, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_double (this.x, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_double (this.y, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_double (this.z, 4);
			}

			if (base.has_field.has_field (5)) {
				base.serialize.write_integer (this.hp, 5);
			}

			return base.serialize.close ();
		}
	}

	public class EntityFix : SprotoTypeBase {
		private static int max_field_count = 6;

		private Int64 _id; // tag 0
		public Int64 id {
			get { return _id; }
			set { base.has_field.set_field (0, true); _id = value; }
		}

		private Int64 _type; // tag 1
		public Int64 type {
			get { return _type; }
			set { base.has_field.set_field (1, true); _type = value; }
		}

		private Int64 _x; // tag 2
		public Int64 x {
			get { return _x; }
			set { base.has_field.set_field (2, true); _x = value; }
		}

		private Int64 _y; // tag 3
		public Int64 y {
			get { return _y; }
			set { base.has_field.set_field (3, true); _y = value; }
		}

		private Int64 _z; // tag 4
		public Int64 z {
			get { return _z; }
			set { base.has_field.set_field (4, true); _z = value; }
		}

		private Int64 _hp; // tag 5
		public Int64 hp {
			get { return _hp; }
			set { base.has_field.set_field (5, true); _hp = value; }
		}

		public EntityFix () : base(max_field_count) {}
		public EntityFix (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.id = base.deserialize.read_integer ();
					break;
				case 1:
					this.type = base.deserialize.read_integer ();
					break;
				case 2:
					this.x = base.deserialize.read_integer ();
					break;
				case 3:
					this.y = base.deserialize.read_integer ();
					break;
				case 4:
					this.z = base.deserialize.read_integer ();
					break;
				case 5:
					this.hp = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.id, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_integer (this.type, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_integer (this.x, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_integer (this.y, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_integer (this.z, 4);
			}

			if (base.has_field.has_field (5)) {
				base.serialize.write_integer (this.hp, 5);
			}

			return base.serialize.close ();
		}
	}

	public class Aoi : SprotoTypeBase {
		private static int max_field_count = 1;

		private List<Entity> _entity; // tag 0
		public List<Entity> entity {
			get { return _entity; }
			set { base.has_field.set_field (0, true); _entity = value; }
		}

		public Aoi () : base(max_field_count) {}
		public Aoi (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.entity = base.deserialize.read_obj_list<Entity> ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_obj (this.entity, 0);
			}

			return base.serialize.close ();
		}
	}

	public class AoiFix : SprotoTypeBase {
		private static int max_field_count = 1;

		private List<EntityFix> _entity; // tag 0
		public List<EntityFix> entity {
			get { return _entity; }
			set { base.has_field.set_field (0, true); _entity = value; }
		}

		public AoiFix () : base(max_field_count) {}
		public AoiFix (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.entity = base.deserialize.read_obj_list<EntityFix> ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_obj (this.entity, 0);
			}

			return base.serialize.close ();
		}
	}

	public class Chat : SprotoTypeBase {
		private static int max_field_count = 5;

		private Int64 _uid; // tag 0
		public Int64 uid {
			get { return _uid; }
			set { base.has_field.set_field (0, true); _uid = value; }
		}

		private string _name; // tag 1
		public string name {
			get { return _name; }
			set { base.has_field.set_field (1, true); _name = value; }
		}

		private string _text; // tag 2
		public string text {
			get { return _text; }
			set { base.has_field.set_field (2, true); _text = value; }
		}

		private Int64 _time; // tag 3
		public Int64 time {
			get { return _time; }
			set { base.has_field.set_field (3, true); _time = value; }
		}

		private Int64 _channel; // tag 4
		public Int64 channel {
			get { return _channel; }
			set { base.has_field.set_field (4, true); _channel = value; }
		}

		public Chat () : base(max_field_count) {}
		public Chat (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.uid = base.deserialize.read_integer ();
					break;
				case 1:
					this.name = base.deserialize.read_string ();
					break;
				case 2:
					this.text = base.deserialize.read_string ();
					break;
				case 3:
					this.time = base.deserialize.read_integer ();
					break;
				case 4:
					this.channel = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.uid, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_string (this.name, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_string (this.text, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_integer (this.time, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_integer (this.channel, 4);
			}

			return base.serialize.close ();
		}
	}

	public class Item : SprotoTypeBase {
		private static int max_field_count = 5;

		private Int64 _uid; // tag 0
		public Int64 uid {
			get { return _uid; }
			set { base.has_field.set_field (0, true); _uid = value; }
		}

		private Int64 _cfg_id; // tag 1
		public Int64 cfg_id {
			get { return _cfg_id; }
			set { base.has_field.set_field (1, true); _cfg_id = value; }
		}

		private Int64 _count; // tag 2
		public Int64 count {
			get { return _count; }
			set { base.has_field.set_field (2, true); _count = value; }
		}

		private Int64 _level; // tag 3
		public Int64 level {
			get { return _level; }
			set { base.has_field.set_field (3, true); _level = value; }
		}

		private Int64 _quality; // tag 4
		public Int64 quality {
			get { return _quality; }
			set { base.has_field.set_field (4, true); _quality = value; }
		}

		public Item () : base(max_field_count) {}
		public Item (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.uid = base.deserialize.read_integer ();
					break;
				case 1:
					this.cfg_id = base.deserialize.read_integer ();
					break;
				case 2:
					this.count = base.deserialize.read_integer ();
					break;
				case 3:
					this.level = base.deserialize.read_integer ();
					break;
				case 4:
					this.quality = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.uid, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_integer (this.cfg_id, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_integer (this.count, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_integer (this.level, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_integer (this.quality, 4);
			}

			return base.serialize.close ();
		}
	}

	public class Bag : SprotoTypeBase {
		private static int max_field_count = 1;

		private List<Item> _item; // tag 0
		public List<Item> item {
			get { return _item; }
			set { base.has_field.set_field (0, true); _item = value; }
		}

		public Bag () : base(max_field_count) {}
		public Bag (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.item = base.deserialize.read_obj_list<Item> ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_obj (this.item, 0);
			}

			return base.serialize.close ();
		}
	}

	public class RankEntry : SprotoTypeBase {
		private static int max_field_count = 4;

		private Int64 _rank; // tag 0
		public Int64 rank {
			get { return _rank; }
			set { base.has_field.set_field (0, true); _rank = value; }
		}

		private string _name; // tag 1
		public string name {
			get { return _name; }
			set { base.has_field.set_field (1, true); _name = value; }
		}

		private Int64 _score; // tag 2
		public Int64 score {
			get { return _score; }
			set { base.has_field.set_field (2, true); _score = value; }
		}

		private Int64 _avatar; // tag 3
		public Int64 avatar {
			get { return _avatar; }
			set { base.has_field.set_field (3, true); _avatar = value; }
		}

		public RankEntry () : base(max_field_count) {}
		public RankEntry (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.rank = base.deserialize.read_integer ();
					break;
				case 1:
					this.name = base.deserialize.read_string ();
					break;
				case 2:
					this.score = base.deserialize.read_integer ();
					break;
				case 3:
					this.avatar = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.rank, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_string (this.name, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_integer (this.score, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_integer (this.avatar, 3);
			}

			return base.serialize.close ();
		}
	}

	public class Rank : SprotoTypeBase {
		private static int max_field_count = 1;

		private List<RankEntry> _entry; // tag 0
		public List<RankEntry> entry {
			get { return _entry; }
			set { base.has_field.set_field (0, true); _entry = value; }
		}

		public Rank () : base(max_field_count) {}
		public Rank (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.entry = base.deserialize.read_obj_list<RankEntry> ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_obj (this.entry, 0);
			}

			return base.serialize.close ();
		}
	}

	public class Map : SprotoTypeBase {
		private static int max_field_count = 1;

		private List<Int64> _tiles; // tag 0
		public List<Int64> tiles {
			get { return _tiles; }
			set { base.has_field.set_field (0, true); _tiles = value; }
		}

		public Map () : base(max_field_count) {}
		public Map (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.tiles = base.deserialize.read_integer_list ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.tiles, 0);
			}

			return base.serialize.close ();
		}
	}

	// ---- 版本兼容实验用（Compat.cs）：Move 加一个字段的两种改法 ----
	// sproto 的编号写在 .sproto 里（字段名后面的那个数），与 protobuf 一样可以自由分配：
	//   MoveV2     = 末尾追加（extra 拿编号 6）
	//   MoveV2Mid  = 中间插入（speed 声明在中间，编号仍是新的 6；上线按编号升序，与声明位置无关）

	public class MoveV2 : SprotoTypeBase {
		private static int max_field_count = 7;

		private Int64 _id; // tag 0
		public Int64 id {
			get { return _id; }
			set { base.has_field.set_field (0, true); _id = value; }
		}

		private double _x; // tag 1
		public double x {
			get { return _x; }
			set { base.has_field.set_field (1, true); _x = value; }
		}

		private double _y; // tag 2
		public double y {
			get { return _y; }
			set { base.has_field.set_field (2, true); _y = value; }
		}

		private double _z; // tag 3
		public double z {
			get { return _z; }
			set { base.has_field.set_field (3, true); _z = value; }
		}

		private double _yaw; // tag 4
		public double yaw {
			get { return _yaw; }
			set { base.has_field.set_field (4, true); _yaw = value; }
		}

		private Int64 _seq; // tag 5
		public Int64 seq {
			get { return _seq; }
			set { base.has_field.set_field (5, true); _seq = value; }
		}

		private Int64 _extra; // tag 6
		public Int64 extra {
			get { return _extra; }
			set { base.has_field.set_field (6, true); _extra = value; }
		}

		public MoveV2 () : base(max_field_count) {}
		public MoveV2 (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.id = base.deserialize.read_integer ();
					break;
				case 1:
					this.x = base.deserialize.read_double ();
					break;
				case 2:
					this.y = base.deserialize.read_double ();
					break;
				case 3:
					this.z = base.deserialize.read_double ();
					break;
				case 4:
					this.yaw = base.deserialize.read_double ();
					break;
				case 5:
					this.seq = base.deserialize.read_integer ();
					break;
				case 6:
					this.extra = base.deserialize.read_integer ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.id, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_double (this.x, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_double (this.y, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_double (this.z, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_double (this.yaw, 4);
			}

			if (base.has_field.has_field (5)) {
				base.serialize.write_integer (this.seq, 5);
			}

			if (base.has_field.has_field (6)) {
				base.serialize.write_integer (this.extra, 6);
			}

			return base.serialize.close ();
		}
	}

	public class MoveV2Mid : SprotoTypeBase {
		private static int max_field_count = 7;

		private Int64 _id; // tag 0
		public Int64 id {
			get { return _id; }
			set { base.has_field.set_field (0, true); _id = value; }
		}

		private double _x; // tag 1
		public double x {
			get { return _x; }
			set { base.has_field.set_field (1, true); _x = value; }
		}

		private double _y; // tag 2
		public double y {
			get { return _y; }
			set { base.has_field.set_field (2, true); _y = value; }
		}

		// 声明位置在中间，编号仍是新的 6：sproto 只认 .sproto 里写的编号，上线按编号升序
		private double _speed; // tag 6
		public double speed {
			get { return _speed; }
			set { base.has_field.set_field (6, true); _speed = value; }
		}

		private double _z; // tag 3
		public double z {
			get { return _z; }
			set { base.has_field.set_field (3, true); _z = value; }
		}

		private double _yaw; // tag 4
		public double yaw {
			get { return _yaw; }
			set { base.has_field.set_field (4, true); _yaw = value; }
		}

		private Int64 _seq; // tag 5
		public Int64 seq {
			get { return _seq; }
			set { base.has_field.set_field (5, true); _seq = value; }
		}

		public MoveV2Mid () : base(max_field_count) {}
		public MoveV2Mid (byte[] buffer) : base(max_field_count, buffer) {
			this.decode ();
		}

		protected override void decode () {
			int tag = -1;
			while (-1 != (tag = base.deserialize.read_tag ())) {
				switch (tag) {
				case 0:
					this.id = base.deserialize.read_integer ();
					break;
				case 1:
					this.x = base.deserialize.read_double ();
					break;
				case 2:
					this.y = base.deserialize.read_double ();
					break;
				case 3:
					this.z = base.deserialize.read_double ();
					break;
				case 4:
					this.yaw = base.deserialize.read_double ();
					break;
				case 5:
					this.seq = base.deserialize.read_integer ();
					break;
				case 6:
					this.speed = base.deserialize.read_double ();
					break;
				default:
					base.deserialize.read_unknow_data ();
					break;
				}
			}
		}

		public override int encode (SprotoStream stream) {
			base.serialize.open (stream);

			if (base.has_field.has_field (0)) {
				base.serialize.write_integer (this.id, 0);
			}

			if (base.has_field.has_field (1)) {
				base.serialize.write_double (this.x, 1);
			}

			if (base.has_field.has_field (2)) {
				base.serialize.write_double (this.y, 2);
			}

			if (base.has_field.has_field (3)) {
				base.serialize.write_double (this.z, 3);
			}

			if (base.has_field.has_field (4)) {
				base.serialize.write_double (this.yaw, 4);
			}

			if (base.has_field.has_field (5)) {
				base.serialize.write_integer (this.seq, 5);
			}

			if (base.has_field.has_field (6)) {
				base.serialize.write_double (this.speed, 6);
			}

			return base.serialize.close ();
		}
	}
}
