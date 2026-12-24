namespace KaraokeX.App;

/// <summary>One mission: a counter of the person and how far it has to go.</summary>
/// <param name="Grade">1 easy to 4 very hard; decides how the trophy shines.</param>
/// <param name="Secret">Not told until it is won.</param>
internal sealed record Trophy(string Id, string Group, string Name, string Text, string Counter, int Goal, int Grade, bool Secret = false);

/// <summary>
/// The missions. An id is stored with the people who have won it, so it must never change; new ones may be added at
/// any time and are won at once by whoever has done enough already.
/// </summary>
internal static class Trophies
{
    public static readonly (string Id, string Name)[] Groups =
        [("sing", "เสียงร้อง"), ("score", "คะแนน"), ("skill", "เทคนิค"), ("songs", "นักสะสมเพลง"), ("loved", "ขวัญใจ"), ("giver", "สายเปย์"), ("party", "ปาร์ตี้"), ("path", "เส้นทางดารา")];

    public static readonly Trophy[] All =
    [
        new("sing-1", "sing", "ไมค์แรก", "ร้องจบ 1 เพลง", "songs", 1, 1),
        new("sing-10", "sing", "เริ่มติดไมค์", "ร้องจบ 10 เพลง", "songs", 10, 1),
        new("sing-30", "sing", "ไมค์ไม่ยอมวาง", "ร้องจบ 30 เพลง", "songs", 30, 2),
        new("sing-100", "sing", "เจ้าของไมค์", "ร้องจบ 100 เพลง", "songs", 100, 3),
        new("sing-300", "sing", "ตู้เพลงเดินได้", "ร้องจบ 300 เพลง", "songs", 300, 3),
        new("sing-1000", "sing", "พันเพลงพันใจ", "ร้องจบ 1,000 เพลง", "songs", 1000, 4),
        new("night-5", "sing", "เครื่องกำลังร้อน", "ร้อง 5 เพลงในคืนเดียว", "mostNight", 5, 1),
        new("night-12", "sing", "เสียงไม่มีหมด", "ร้อง 12 เพลงในคืนเดียว", "mostNight", 12, 3),
        new("long-300", "sing", "มหากาพย์", "ร้องเพลงที่ยาว 5 นาทีขึ้นไปจนจบ", "longest", 300, 2),
        new("film-5", "sing", "ตัวจริงเอ็มวี", "ร้องคาราโอเกะวีดีโอจบ 5 เพลง", "films", 5, 2),

        new("star-3", "score", "สามดาวแรก", "ได้ 3 ดาวขึ้นไป", "stars3", 1, 1),
        new("star-4", "score", "สี่ดาวก็มา", "ได้ 4 ดาวขึ้นไป", "stars4", 1, 1),
        new("star-5", "score", "ห้าดาวแรก", "ได้ 5 ดาว", "stars5", 1, 2),
        new("star-5-10", "score", "เก็บดาว", "ได้ 5 ดาว 10 เพลง", "stars5", 10, 2),
        new("star-5-50", "score", "ดาวเต็มฟ้า", "ได้ 5 ดาว 50 เพลง", "stars5", 50, 3),
        new("star-5-200", "score", "ทางช้างเผือก", "ได้ 5 ดาว 200 เพลง", "stars5", 200, 4),
        new("best-95", "score", "เกือบเต็ม", "ได้ 95 คะแนนขึ้นไป", "best", 95, 3),
        new("best-99", "score", "ไร้ที่ติ", "ได้ 99 คะแนนขึ้นไป", "best", 99, 4),
        new("row-3", "score", "แฮตทริก", "ได้ 5 ดาวติดกัน 3 เพลง", "row", 3, 3),
        new("row-10", "score", "หยุดไม่อยู่", "ได้ 5 ดาวติดกัน 10 เพลง", "row", 10, 4),

        new("combo-30", "skill", "ต่อเนื่อง", "คอมโบ 30", "combo", 30, 1),
        new("combo-60", "skill", "ไหลลื่น", "คอมโบ 60", "combo", 60, 2),
        new("combo-120", "skill", "ไม่มีหลุด", "คอมโบ 120", "combo", 120, 3),
        new("combo-250", "skill", "เครื่องจักรเสียง", "คอมโบ 250", "combo", 250, 4),
        new("pitch-95", "skill", "หูเทพ", "เสียงตรงคีย์ 95 คะแนน", "pitch", 95, 3),
        new("timing-95", "skill", "จังหวะเป๊ะ", "ตรงจังหวะ 95 คะแนน", "timing", 95, 2),
        new("sustain-95", "skill", "ลมหายใจยาว", "ลากเสียง 95 คะแนน", "sustain", 95, 3),
        new("vibrato-95", "skill", "ลูกคอสะท้านใจ", "ลูกคอ 95 คะแนน", "vibrato", 95, 3),
        new("round-80", "skill", "ครบเครื่อง", "ได้ 80 ขึ้นไปทั้งสี่ด้านในเพลงเดียว", "round", 80, 2),
        new("round-90", "skill", "ปรมาจารย์", "ได้ 90 ขึ้นไปทั้งสี่ด้านในเพลงเดียว", "round", 90, 4),

        new("songs-10", "songs", "เปิดสมุดเพลง", "ร้องเพลงไม่ซ้ำกัน 10 เพลง", "codes", 10, 1),
        new("songs-50", "songs", "สมุดเพลงเริ่มหนา", "ร้องเพลงไม่ซ้ำกัน 50 เพลง", "codes", 50, 2),
        new("songs-150", "songs", "สารานุกรมเพลง", "ร้องเพลงไม่ซ้ำกัน 150 เพลง", "codes", 150, 3),
        new("songs-500", "songs", "หอสมุดแห่งเสียง", "ร้องเพลงไม่ซ้ำกัน 500 เพลง", "codes", 500, 4),
        new("artists-10", "songs", "ชอบหลายวง", "ร้องเพลงของศิลปิน 10 ราย", "artists", 10, 1),
        new("artists-40", "songs", "รู้จักทุกวง", "ร้องเพลงของศิลปิน 40 ราย", "artists", 40, 2),
        new("artists-120", "songs", "ทัวร์ทุกค่าย", "ร้องเพลงของศิลปิน 120 ราย", "artists", 120, 4),
        new("better-1", "songs", "ดีกว่าเมื่อวาน", "ร้องเพลงเดิมได้มากกว่าสถิติตัวเอง 5 คะแนน", "better", 1, 1),
        new("better-20", "songs", "ซ้อมแล้วเห็นผล", "ทำลายสถิติตัวเอง 20 ครั้ง ครั้งละ 5 คะแนนขึ้นไป", "better", 20, 3),
        new("key-10", "songs", "รู้คีย์ตัวเอง", "ปรับคีย์ให้เข้ากับเสียงแล้วร้องจบ 10 เพลง", "keyed", 10, 2),

        new("got-1", "loved", "ของขวัญชิ้นแรก", "ได้รับของขวัญ 1 ชิ้น", "got", 1, 1),
        new("got-50", "loved", "มีคนเชียร์", "ได้รับของขวัญ 50 ชิ้น", "got", 50, 1),
        new("got-500", "loved", "แฟนคลับแน่น", "ได้รับของขวัญ 500 ชิ้น", "got", 500, 3),
        new("got-3000", "loved", "ล้นเวที", "ได้รับของขวัญ 3,000 ชิ้น", "got", 3000, 4),
        new("got-all", "loved", "ครบทุกอย่าง", "ได้รับของขวัญครบทั้ง 8 แบบ", "gotKinds", 8, 2),
        new("song-300", "loved", "เพลงนี้โดน", "ได้ของขวัญ 300 แต้มในเพลงเดียว", "oneSong", 300, 1),
        new("song-1500", "loved", "เวทีสะเทือน", "ได้ของขวัญ 1,500 แต้มในเพลงเดียว", "oneSong", 1500, 3),
        new("song-5000", "loved", "ฝนของขวัญ", "ได้ของขวัญ 5,000 แต้มในเพลงเดียว", "oneSong", 5000, 4),
        new("fans-5", "loved", "ขวัญใจทั้งโต๊ะ", "มีคนส่งของขวัญให้ 5 คน", "fans", 5, 2),
        new("fans-25", "loved", "ขวัญใจมหาชน", "มีคนส่งของขวัญให้ 25 คน", "fans", 25, 4),

        new("gave-1", "giver", "ให้เป็นคนแรก", "ส่งของขวัญ 1 ชิ้น", "gave", 1, 1),
        new("gave-50", "giver", "ใจดี", "ส่งของขวัญ 50 ชิ้น", "gave", 50, 1),
        new("gave-500", "giver", "ใจดีไม่มีหมด", "ส่งของขวัญ 500 ชิ้น", "gave", 500, 3),
        new("spent-2000", "giver", "สายเปย์", "ส่งของขวัญรวม 2,000 เหรียญ", "spent", 2000, 2),
        new("spent-20000", "giver", "เปย์ไม่อั้น", "ส่งของขวัญรวม 20,000 เหรียญ", "spent", 20_000, 3),
        new("spent-100000", "giver", "ตำนานสายเปย์", "ส่งของขวัญรวม 100,000 เหรียญ", "spent", 100_000, 4),
        new("gave-all", "giver", "เหมาทั้งร้าน", "ส่งของขวัญครบทั้ง 8 แบบ", "gaveKinds", 8, 2),
        new("to-3", "giver", "แบ่งปัน", "ส่งของขวัญให้ 3 คน", "to", 3, 1),
        new("to-15", "giver", "ให้ทุกคน", "ส่งของขวัญให้ 15 คน", "to", 15, 3),
        new("boats-10", "giver", "กองเรือหางยาว", "ส่งเรือหางยาว 10 ลำ", "boats", 10, 3),

        new("party-2", "party", "แล้วเจอกันใหม่", "มาร้องเพลง 2 คืน", "nights", 2, 1),
        new("party-7", "party", "ขาประจำ", "มาร้องเพลง 7 คืน", "nights", 7, 2),
        new("party-30", "party", "บ้านหลังที่สอง", "มาร้องเพลง 30 คืน", "nights", 30, 3),
        new("party-100", "party", "ร้อยคืนไม่มีเบื่อ", "มาร้องเพลง 100 คืน", "nights", 100, 4),
        new("champ-1", "party", "แชมป์คืนนี้", "ขึ้นอันดับ 1 ในคืนที่มีคนร้องอย่างน้อย 3 คน", "champion", 1, 2),
        new("champ-5", "party", "แชมป์ห้าสมัย", "ขึ้นอันดับ 1 ห้าคืน", "champion", 5, 3),
        new("champ-25", "party", "เจ้าเวที", "ขึ้นอันดับ 1 ยี่สิบห้าคืน", "champion", 25, 4),
        new("late-1", "party", "ตีหนึ่งแล้วนะ", "ร้องเพลงตอนตีหนึ่งถึงตีสี่", "late", 1, 1, true),
        new("dawn-1", "party", "ปลุกไก่ให้ตื่น", "ร้องเพลงตอนตีสี่ถึงหกโมงเช้า", "dawn", 1, 2, true),
        new("fun-1", "party", "ร้องเอามัน", "ร้องจนจบเพลงทั้งที่ได้ไม่ถึง 20 คะแนน", "fun", 1, 1, true),

        new("level-5", "path", "ก้าวแรกบนเวที", "ถึงเลเวล 5", "level", 5, 1),
        new("level-10", "path", "เลขสองหลัก", "ถึงเลเวล 10", "level", 10, 2),
        new("level-20", "path", "รุ่นพี่", "ถึงเลเวล 20", "level", 20, 3),
        new("level-35", "path", "ตัวท็อป", "ถึงเลเวล 35", "level", 35, 3),
        new("level-50", "path", "ครึ่งร้อย", "ถึงเลเวล 50", "level", 50, 4),
        new("rank-3", "path", "เริ่มมีชื่อ", "ถึงแรงก์ 3 " + Ranks.Name(3), "rank", 3, 1),
        new("rank-5", "path", "ขึ้นป้ายไฟ", "ถึงแรงก์ 5 " + Ranks.Name(5), "rank", 5, 2),
        new("rank-7", "path", "แถวหน้า", "ถึงแรงก์ 7 " + Ranks.Name(7), "rank", 7, 3),
        new("rank-9", "path", "เหนือเมฆ", "ถึงแรงก์ 9 " + Ranks.Name(9), "rank", 9, 4),
        new("rank-10", "path", "จารึกชื่อ", "ถึงแรงก์ 10 " + Ranks.Name(10), "rank", 10, 4),
    ];
}
